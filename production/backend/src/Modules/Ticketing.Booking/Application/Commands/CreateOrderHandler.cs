using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Application;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Money;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;

namespace Ticketing.Booking.Application.Commands;

/// <summary>Checkout từ hold. Buyer đã được chuẩn hóa (trim) ở tầng API.</summary>
public sealed record CreateOrderCommand(
    Guid HoldId,
    BuyerSnapshot Buyer,
    bool TermsAccepted,
    long AcceptedTotal,
    string? IdempotencyKey,
    int AcceptedFeePolicyVersion,
    /// <summary>
    /// Currency buyer đã thấy khi xác nhận. TUỲ chọn: thiếu thì bỏ qua kiểm tra
    /// (client cũ vẫn chạy được), có thì lệch với giá máy chủ là PriceChanged — đúng
    /// như cách <c>acceptedTotal</c> đã bắt đổi giá.
    /// </summary>
    string? AcceptedCurrency = null);

public sealed record CreateOrderQuote(
    bool Success,
    BookingErrorCode? ErrorCode = null,
    string? ErrorMessage = null,
    long? TicketSubtotalMinor = null,
    long? PlatformFeeMinor = null,
    long? VatOnFeeMinor = null,
    long? BuyerTotalMinor = null,
    string? Currency = null,
    string? FeeBearer = null,
    Guid? FeePolicyId = null,
    int? FeePolicyVersion = null);

public sealed record CreateOrderResult(
    bool Success,
    Guid? OrderId = null,
    bool IdempotentReplay = false,
    BookingErrorCode? ErrorCode = null,
    string? ErrorMessage = null,
    long? AmountMinor = null,
    string? Currency = null,
    long? TicketSubtotalMinor = null,
    long? PlatformFeeMinor = null,
    long? VatOnFeeMinor = null,
    long? BuyerTotalMinor = null,
    string? FeeBearer = null,
    Guid? FeePolicyId = null,
    int? FeePolicyVersion = null)
{
    public static CreateOrderResult Ok(Guid orderId, long amountMinor, string currency) =>
        new(true, orderId, AmountMinor: amountMinor, Currency: currency);

    public static CreateOrderResult Replay(Guid orderId, long amountMinor, string currency) =>
        new(true, orderId, IdempotentReplay: true, AmountMinor: amountMinor, Currency: currency);

    public static CreateOrderResult Fail(
        BookingErrorCode code, string? message = null, long? amountMinor = null, string? currency = null,
        FeeCalculationSnapshot? fee = null) =>
        new(false, ErrorCode: code, ErrorMessage: message, AmountMinor: amountMinor, Currency: currency,
            TicketSubtotalMinor: fee?.TicketSubtotalMinor, PlatformFeeMinor: fee?.PlatformFeeMinor,
            VatOnFeeMinor: fee?.VatOnFeeMinor, BuyerTotalMinor: fee?.BuyerTotalMinor,
            FeeBearer: fee?.FeeBearer.ToString(), FeePolicyId: fee?.Policy.Id,
            FeePolicyVersion: fee?.Policy.Version);
}

/// <summary>
/// Checkout: hold (owner-scoped, còn hạn) → validate buyer/terms → giá máy chủ từ
/// Catalog → snapshot OrderItem → Order PendingPayment.
///
/// Ranh giới Payment: handler này KHÔNG gọi PayPal/VNPay. Payment khởi tạo thanh toán qua
/// POST /api/payments/attempts và tự đọc amount/currency từ order. Hold KHÔNG chuyển
/// sang Converted ở bước này — PaymentSettlementService mới là chủ sở hữu transition đó
/// (kèm MarkSold trong cùng transaction).
///
/// Khóa hold trước khi tạo order; order row chưa tồn tại nên chưa thể khóa. Các luồng settlement
/// và cancel khóa order trước hold; expiry worker chỉ khóa order và không chờ hold.
/// </summary>
public sealed class CreateOrderHandler(
    ICrossModuleUnitOfWork uow,
    BookingIdempotencyStore idempotency,
    ICatalogTicketTypeReader catalogReader,
    ICatalogShowMapReader catalogShowMap,
    IShowAccessibilityChecker showAccessibility,
    IInventoryItemMetadataReader inventoryMetadata,
    FeePolicyService feePolicies,
    BookingDbContext bookingDb,
    ILogger<CreateOrderHandler> logger)
{
    private readonly ICatalogShowMapReader _catalogShowMap = catalogShowMap;

    public async Task<CreateOrderResult> HandleAsync(
        CreateOrderCommand command, Guid actorId, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);

        try
        {
            // 1. Idempotency trước mọi ghi — scope riêng "orders:create".
            if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
            {
                var fingerprint = BookingIdempotencyStore.ComputeOrderFingerprint(
                    command.HoldId, command.Buyer, command.AcceptedTotal, command.AcceptedFeePolicyVersion,
                    command.AcceptedCurrency);

                var check = await idempotency.AcquireAsync(
                    BookingIdempotencyStore.CreateOrderScope,
                    actorId,
                    command.IdempotencyKey,
                    fingerprint,
                    dbNow,
                    ct);

                if (check.Decision == IdempotencyDecision.Conflict)
                {
                    await uow.RollbackAsync(ct);
                    return CreateOrderResult.Fail(
                        BookingErrorCode.IdempotencyKeyReused, "Idempotency key reused with different request");
                }

                if (check.Decision == IdempotencyDecision.InProgress)
                {
                    await uow.RollbackAsync(ct);
                    return CreateOrderResult.Fail(
                        BookingErrorCode.ConcurrentModification,
                        "Request with this idempotency key is still processing; retry shortly");
                }

                if (check.Decision == IdempotencyDecision.Replay)
                {
                    var orderId = check.Record!.ResourceId!.Value;
                    var replayed = await bookingDb.Orders.AsNoTracking()
                        .Where(o => o.Id == orderId && o.ActorId == actorId)
                        .Select(o => new { o.AmountMinor, o.Currency, o.BuyerTotalMinor })
                        .FirstOrDefaultAsync(ct);

                    await uow.RollbackAsync(ct);

                    if (replayed is null)
                    {
                        // Bản ghi Completed nhưng resource không còn đọc được — KHÔNG tạo
                        // order mới (sẽ vi phạm "một hold = một order").
                        logger.LogError(
                            "Idempotent replay for order {OrderId} has no readable order; client must use a new key.",
                            orderId);
                        return CreateOrderResult.Fail(BookingErrorCode.IdempotencyReplayUnavailable);
                    }

                    return CreateOrderResult.Replay(orderId, replayed.BuyerTotalMinor, replayed.Currency);
                }
            }

            // 2. Lock hold theo OWNER — vừa chốt race với cancel/settle, vừa chặn đoán ID.
            if (!await TryLockHoldAsync(command.HoldId, actorId, ct))
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.HoldNotOwned);
            }

            var hold = await bookingDb.Holds
                .Include(h => h.Items)
                .FirstOrDefaultAsync(h => h.Id == command.HoldId, ct);
            if (hold is null)
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.HoldNotOwned);
            }

            // 3. Trạng thái hold
            if (hold.ExpiresAt <= dbNow)
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.HoldExpired);
            }

            if (hold.Status != HoldStatus.Active)
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.HoldNotActive);
            }

            if (await bookingDb.Orders.AnyAsync(o => o.HoldId == hold.Id, ct))
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            // Recheck Catalog after owning the hold lock. A hold can outlive a cancellation
            // or a ticket type closing, and the buyer must see that before creating an order.
            if (!await showAccessibility.IsSubscribableAsync(hold.ShowId, ct))
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.TicketTypeNotActive, "Show is no longer available");
            }

            // 4. Buyer + terms — server validate, không tin client.
            var validationError = ValidateBuyer(command);
            if (validationError is not null)
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.Validation, validationError);
            }

            // 5. Giá máy chủ (authoritative) — client acceptedTotal chỉ để phát hiện đổi giá.
            var priced = await PriceAsync(hold, dbNow, ct);
            if (priced.ErrorCode is not null)
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(priced.ErrorCode.Value, priced.ErrorMessage);
            }

            if (priced.BuyerTotalMinor != command.AcceptedTotal
                || priced.Fee.Policy.Version != command.AcceptedFeePolicyVersion
                || (command.AcceptedCurrency is { Length: > 0 } accepted
                    && !string.Equals(accepted.Trim(), priced.Currency, StringComparison.OrdinalIgnoreCase)))
            {
                await uow.RollbackAsync(ct);
                BookingMetrics.RecordPriceChanged();
                return CreateOrderResult.Fail(
                    BookingErrorCode.PriceChanged,
                    "Accepted total or currency does not match the server price.",
                    priced.BuyerTotalMinor, priced.Currency, priced.Fee);
            }

            // 6. Ghi Order + OrderItems (UNIQUE orders.HoldId chống hai order cho một hold).
            var catalogSnapshot = priced.CatalogSnapshot!;
            var order = new Order
            {
                Id = Guid.NewGuid(),
                HoldId = hold.Id,
                ActorId = actorId,
                Status = OrderStatus.PendingPayment,
                AmountMinor = priced.AmountMinor,
                TicketSubtotalMinor = priced.AmountMinor,
                PlatformFeeMinor = priced.Fee.PlatformFeeMinor,
                VatOnFeeMinor = priced.Fee.VatOnFeeMinor,
                BuyerTotalMinor = priced.BuyerTotalMinor,
                FeeBearer = priced.Fee.FeeBearer.ToString(),
                FeePolicyId = priced.Fee.Policy.Id,
                FeePolicyVersion = priced.Fee.Policy.Version,
                FeeCalculationParametersJson = priced.Fee.ParametersJson,
                FeeRoundingMode = priced.Fee.Policy.RoundingMode.ToString(),
                RefundFeeRulesJson = priced.Fee.Policy.CanonicalRefundFeeRulesJson,
                OrganizerPayableMinor = priced.Fee.OrganizerPayableMinor,
                PayoutStatus = Ticketing.Booking.Domain.PayoutStatus.Calculated,
                // Currency chụp từ Catalog cùng lúc với giá. Order là bản ghi tài chính
                // tự đủ: đổi Event.Currency về sau không được làm nó sai nghĩa.
                Currency = priced.Currency,
                EventId = catalogSnapshot.EventId,
                ShowId = hold.ShowId,
                ShowEndAt = catalogSnapshot.ShowEndAt,
                EventName = catalogSnapshot.EventName,
                ShowStartAt = catalogSnapshot.ShowStartAt,
                VenueName = catalogSnapshot.VenueName,
                VenueAddress = FormatVenueAddress(catalogSnapshot),
                // Kế thừa deadline của hold — checkout KHÔNG gia hạn TTL.
                ExpiresAt = hold.ExpiresAt,
                CreatedAt = dbNow,

                // Snapshot buyer + bằng chứng chấp thuận, ghi CÙNG transaction này.
                // Mốc thời gian lấy từ dbNow (NOW() của DB) chứ không lấy DateTime.UtcNow
                // của tiến trình — không tin clock client và không lệch với CreatedAt.
                // ValidateBuyer() đã chạy ở bước 4 nên 6 trường này luôn đủ và TermsAccepted=true.
                BuyerFullName = command.Buyer.FullName,
                BuyerEmail = command.Buyer.Email,
                BuyerPhone = command.Buyer.Phone,
                TermsAccepted = true,
                TermsVersion = command.Buyer.TermsVersion,
                TermsAcceptedAt = dbNow,

                Items = priced.Items
            };

            // 6b. D10a — ghi allocation ghế NGAY TRONG transaction này, theo thứ tự lựa chọn
            // đã lưu ở lúc giữ chỗ. Dòng GA không có allocation; mỗi TicketType hoặc toàn ghế
            // hoặc toàn GA nên số allocation phải bằng Quantity của dòng đó — lệch là dữ liệu
            // sai, dừng luôn thay vì tạo order mà vé không gắn được ghế.
            foreach (var group in priced.SeatAllocations.GroupBy(a => a.TicketTypeId))
            {
                var item = order.Items.Single(i => i.TicketTypeId == group.Key);
                var ordinal = 0;
                foreach (var draft in group)
                {
                    item.SeatAllocations.Add(new OrderItemSeatAllocation
                    {
                        Id = Guid.NewGuid(),
                        OrderItemId = item.Id,
                        TicketOrdinal = ++ordinal,
                        InventoryUnitId = draft.InventoryUnitId,
                        SeatLabel = draft.SeatLabel,
                        SectionId = draft.SectionId,
                        ShowId = hold.ShowId,
                        MapVersionId = null
                    });
                }

                if (item.SeatAllocations.Count != item.Quantity)
                {
                    await uow.RollbackAsync(ct);
                    return CreateOrderResult.Fail(
                        BookingErrorCode.InventoryUnavailable,
                        $"Seat allocation count {item.SeatAllocations.Count} does not match quantity {item.Quantity}.");
                }
            }

            if (priced.SeatAllocations.Count > 0)
                await ReleaseExpiredAllocationsForSeatsAsync(hold.ShowId,
                    priced.SeatAllocations.Select(a => a.InventoryUnitId).ToArray(), dbNow, ct);
            bookingDb.Orders.Add(order);

            try
            {
                await bookingDb.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_orders_HoldId" })
            {
                // UNIQUE (HoldId) — hai checkout đồng thời cùng hold: chỉ một thắng.
                await uow.RollbackAsync(ct);
                logger.LogInformation(
                    ex, "Concurrent checkout for hold {HoldId} lost the unique HoldId race.", hold.Id);
                return CreateOrderResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_order_item_seat_allocations_active_show_seat" })
            {
                await uow.RollbackAsync(ct);
                return CreateOrderResult.Fail(BookingErrorCode.InventoryUnavailable,
                    "Seat already has an active order allocation.");
            }

            // 7. Complete idempotency record cùng transaction.
            if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
            {
                await idempotency.CompleteAsync(
                    BookingIdempotencyStore.CreateOrderScope,
                    actorId,
                    command.IdempotencyKey,
                    order.Id,
                    201,
                    ct);
            }

            await uow.CommitAsync(ct);
            return new CreateOrderResult(true, order.Id, AmountMinor: order.AmountMinor, Currency: order.Currency,
                TicketSubtotalMinor: order.TicketSubtotalMinor, PlatformFeeMinor: order.PlatformFeeMinor,
                VatOnFeeMinor: order.VatOnFeeMinor, BuyerTotalMinor: order.BuyerTotalMinor, FeeBearer: order.FeeBearer,
                FeePolicyId: order.FeePolicyId, FeePolicyVersion: order.FeePolicyVersion);
        }
        catch
        {
            await uow.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<CreateOrderQuote> GetQuoteAsync(Guid holdId, Guid actorId, CancellationToken ct)
    {
        var hold = await bookingDb.Holds.Include(h => h.Items)
            .SingleOrDefaultAsync(h => h.Id == holdId && h.ActorId == actorId, ct);
        if (hold is null)
            return new CreateOrderQuote(false, BookingErrorCode.HoldNotOwned, "The hold is not active or is unavailable.");

        var dbNow = await ReadDbNowAsync(ct);
        if (hold.Status != HoldStatus.Active || hold.ExpiresAt <= dbNow)
            return new CreateOrderQuote(false, BookingErrorCode.HoldNotOwned, "The hold is not active or is unavailable.");
        if (await bookingDb.Orders.AnyAsync(order => order.HoldId == holdId, ct))
            return new CreateOrderQuote(false, BookingErrorCode.OrderAlreadyCreated, "An order already exists for this hold.");
        if (!await showAccessibility.IsSubscribableAsync(hold.ShowId, ct))
            return new CreateOrderQuote(false, BookingErrorCode.TicketTypeNotActive, "The show is no longer available.");

        var priced = await PriceAsync(hold, dbNow, ct);
        if (priced.ErrorCode is not null)
            return new CreateOrderQuote(false, priced.ErrorCode, priced.ErrorMessage ?? priced.ErrorCode.ToString());
        return new CreateOrderQuote(true, TicketSubtotalMinor: priced.AmountMinor,
            PlatformFeeMinor: priced.Fee.PlatformFeeMinor, VatOnFeeMinor: priced.Fee.VatOnFeeMinor,
            BuyerTotalMinor: priced.BuyerTotalMinor, Currency: priced.Currency,
            FeeBearer: priced.Fee.FeeBearer.ToString(), FeePolicyId: priced.Fee.Policy.Id,
            FeePolicyVersion: priced.Fee.Policy.Version);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async Task ReleaseExpiredAllocationsForSeatsAsync(
        Guid showId, Guid[] inventoryUnitIds, DateTime dbNow, CancellationToken ct)
    {
        // Only expired payment windows are eligible. Lock the old orders first so a
        // payment webhook cannot change their status between eligibility and release.
        await bookingDb.Database.ExecuteSqlRawAsync("""
            WITH stale AS (
                SELECT o."Id" FROM "orders" o
                WHERE o."Status" = 'PendingPayment' AND o."ExpiresAt" <= @now
                  AND EXISTS (
                    SELECT 1 FROM "order_items" i JOIN "order_item_seat_allocations" a ON a."OrderItemId" = i."Id"
                    WHERE i."OrderId" = o."Id" AND a."ShowId" = @show
                      AND a."InventoryUnitId" = ANY(@seats) AND a."ReleasedAt" IS NULL)
                ORDER BY o."Id" FOR UPDATE OF o
            )
            UPDATE "orders" o SET "Status" = 'Expired' FROM stale WHERE o."Id" = stale."Id";
            UPDATE "order_item_seat_allocations" a SET "ReleasedAt" = @now
            FROM "order_items" i JOIN "orders" o ON i."OrderId" = o."Id"
            WHERE a."OrderItemId" = i."Id" AND o."Status" = 'Expired'
              AND a."ShowId" = @show AND a."InventoryUnitId" = ANY(@seats) AND a."ReleasedAt" IS NULL;
            """, [new NpgsqlParameter("now", dbNow), new NpgsqlParameter("show", showId),
                new NpgsqlParameter("seats", inventoryUnitIds)], ct);
    }

    private async Task<DateTime> ReadDbNowAsync(CancellationToken ct)
    {
        if (!bookingDb.Database.IsRelational()) return DateTime.UtcNow;
        var now = await bookingDb.Database.SqlQueryRaw<DateTime>("SELECT NOW() AS \"Value\"").SingleAsync(ct);
        return DateTime.SpecifyKind(now, DateTimeKind.Utc);
    }

    /// <summary>SELECT ... FOR UPDATE theo cả Id và ActorId — trả false nếu không có row của actor.</summary>
    private async Task<bool> TryLockHoldAsync(Guid holdId, Guid actorId, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using var cmd = new NpgsqlCommand(
            """SELECT "Id" FROM "holds" WHERE "Id" = @id AND "ActorId" = @actorId FOR UPDATE""",
            conn, uow.Transaction);
        cmd.Parameters.AddWithValue("id", holdId);
        cmd.Parameters.AddWithValue("actorId", actorId);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static string? ValidateBuyer(CreateOrderCommand command)
    {
        if (!command.TermsAccepted)
            return "termsAccepted must be true.";

        var buyer = command.Buyer;
        if (string.IsNullOrEmpty(buyer.FullName) || buyer.FullName.Length is < 1 or > 200)
            return "buyer.fullName must be 1..200 characters.";

        if (string.IsNullOrEmpty(buyer.Email) || buyer.Email.Length is < 3 or > 254 || !LooksLikeEmail(buyer.Email))
            return "buyer.email must be a valid email address of 3..254 characters.";

        if (string.IsNullOrEmpty(buyer.Phone) || buyer.Phone.Length is < 8 or > 20)
            return "buyer.phone must be 8..20 characters.";

        if (string.IsNullOrEmpty(buyer.TermsVersion) || buyer.TermsVersion.Length is < 1 or > 64)
            return "termsVersion must be 1..64 characters.";

        if (command.AcceptedTotal < 0)
            return "acceptedTotal must be zero or greater.";

        return null;
    }

    private static bool LooksLikeEmail(string email)
    {
        var at = email.IndexOf('@');
        return at > 0
            && at == email.LastIndexOf('@')
            && at < email.Length - 1
            && email.IndexOf(' ') < 0;
    }

    /// <summary>D10a: ghế + metadata đã chụp lúc tạo order, chờ gán TicketOrdinal khi dựng order.</summary>
    private sealed record SeatAllocationDraft(
        Guid TicketTypeId, Guid InventoryUnitId, string SeatLabel, Guid SectionId);

    private readonly record struct PricedOrder(
        long AmountMinor,
        string Currency,
        List<OrderItem> Items,
        TicketTypeValidationDto? CatalogSnapshot,
        /// <summary>D10a: ghế của từng vé theo đúng thứ tự khách chọn, không sắp xếp id.</summary>
        List<SeatAllocationDraft> SeatAllocations,
        FeeCalculationSnapshot Fee,
        BookingErrorCode? ErrorCode,
        string? ErrorMessage)
    {
        public long BuyerTotalMinor => Fee.BuyerTotalMinor;
    }

    /// <summary>
    /// Gom số lượng theo TicketTypeId rồi chụp đơn giá + currency hiện hành từ Catalog.
    ///
    /// <para><b>Đơn vị.</b> <c>amountMinor</c> là số nguyên theo minor unit CỦA CHÍNH
    /// currency đó (VND 0 chữ số → 1 đồng = 1 minor unit; 2 chữ số → ×100). Hệ số do
    /// <see cref="CurrencyCatalog"/> quyết định, không nhân 100 trong domain; làm tròn
    /// nửa ra xa số 0 là quyết định đã có cho VND và giữ nguyên cho currency mới.</para>
    ///
    /// <para><b>Một order = một currency.</b> Order chỉ lưu được một cột currency, nên
    /// nếu các hạng vé trong hold không thống nhất thì phải từ chối chứ không tự chọn một
    /// currency để ghi — nếu không, số tiền sẽ mang nghĩa sai. (Với dữ liệu hợp lệ mọi
    /// hạng vé của một show đều cùng event nên cùng currency; đây là lưới an toàn cho
    /// dữ liệu lệch.)</para>
    /// </summary>
    private async Task<PricedOrder> PriceAsync(Hold hold, DateTime dbNow, CancellationToken ct)
    {
        var seatIds = hold.Items
            .Where(i => i.InventoryUnitId.HasValue)
            .Select(i => i.InventoryUnitId!.Value)
            .ToArray();
        var bucketIds = hold.Items
            .Where(i => i.BucketId.HasValue)
            .Select(i => i.BucketId!.Value)
            .Distinct()
            .ToArray();

        // D10a: metadata đọc qua CONTRACT của Inventory, không mở DbContext của module khác.
        var seats = seatIds.Length == 0
            ? new Dictionary<Guid, InventorySeatMetadata>()
            : await inventoryMetadata.GetSeatsAsync(seatIds, ct);

        var bucketTicketTypes = bucketIds.Length == 0
            ? new Dictionary<Guid, Guid>()
            : await inventoryMetadata.GetBucketTicketTypeIdsAsync(hold.ShowId, bucketIds, ct);

        // D10a: dòng ghế nào thiếu SelectionOrdinal là hold tạo trước migration — không
        // có căn cứ để biết vé số N là ghế nào, và đoán bằng cách sắp xếp id là sai.
        // Từ chối checkout thay vì cấp nhầm ghế.
        if (hold.Items.Any(i => i.InventoryUnitId.HasValue && i.SelectionOrdinal is null))
            return Fail(BookingErrorCode.InventoryUnavailable,
                "Hold predates seat selection order; seats cannot be allocated.");

        var quantities = new Dictionary<Guid, int>();
        var seatDrafts = new List<(Guid TicketTypeId, InventorySeatMetadata Seat)>();

        foreach (var item in hold.Items)
        {
            Guid ticketTypeId;
            if (item.InventoryUnitId.HasValue)
            {
                if (!seats.TryGetValue(item.InventoryUnitId.Value, out var seat) || seat.ShowId != hold.ShowId)
                    return Fail(BookingErrorCode.InventoryUnavailable, "Hold item no longer resolves to inventory.");
                ticketTypeId = seat.TicketTypeId;
                seatDrafts.Add((seat.TicketTypeId, seat));
            }
            else
            {
                if (!bucketTicketTypes.TryGetValue(item.BucketId!.Value, out var gaTicketType))
                    return Fail(BookingErrorCode.InventoryUnavailable, "Hold item no longer resolves to inventory.");
                ticketTypeId = gaTicketType;
            }

            quantities[ticketTypeId] = quantities.GetValueOrDefault(ticketTypeId) + item.Quantity;
        }

        // Sắp lại ghế theo thứ tự khách chọn đã lưu ở lúc giữ chỗ. Đây là thứ tự duy nhất
        // được phép dùng để gán vé ↔ ghế.
        var seatOrder = hold.Items
            .Where(i => i.InventoryUnitId.HasValue)
            .ToDictionary(i => i.InventoryUnitId!.Value, i => i.SelectionOrdinal!.Value);
        seatDrafts = seatDrafts
            .OrderBy(d => seatOrder[d.Seat.InventoryUnitId])
            .ToList();

        if (quantities.Count == 0)
            return Fail(BookingErrorCode.InventoryUnavailable, "Hold has no items to price.");

        var ticketTypes = await catalogReader.GetBatchByIdsAsync(quantities.Keys, ct);

        long amount = 0;
        string? currency = null;
        TicketTypeValidationDto? catalogSnapshot = null;
        var items = new List<OrderItem>(quantities.Count);
        // Sắp theo TicketTypeId để order_items có thứ tự ổn định giữa các lần chạy.
        foreach (var (ticketTypeId, quantity) in quantities.OrderBy(q => q.Key))
        {
            if (!ticketTypes.TryGetValue(ticketTypeId, out var ticketType) || ticketType.Price < 0 || ticketType.ShowId != hold.ShowId)
                return Fail(BookingErrorCode.TicketTypeNotFound, "Ticket type is not available for pricing.");

            if (!ticketType.IsSellableAt(dbNow))
                return Fail(BookingErrorCode.TicketTypeNotActive, "Ticket type is no longer on sale.");

            if (currency is null) currency = ticketType.Currency;
            else if (!string.Equals(currency, ticketType.Currency, StringComparison.OrdinalIgnoreCase))
                return Fail(
                    BookingErrorCode.CurrencyMismatch,
                    "Ticket types in the same order must use a single currency.");

            if (!CurrencyCatalog.IsSupported(currency))
                return Fail(
                    BookingErrorCode.CurrencyMismatch,
                    $"Ticket type currency '{currency}' is not supported.");

            catalogSnapshot ??= ticketType;

            var unitPriceMinor = CurrencyCatalog.ToMinor(ticketType.Price, currency);
            amount = checked(amount + checked((long)quantity * unitPriceMinor));

            items.Add(new OrderItem
            {
                Id = Guid.NewGuid(),
                TicketTypeId = ticketTypeId,
                TicketTypeName = ticketType.Name,
                UnitPriceMinor = unitPriceMinor,
                Quantity = quantity
            });
        }

        // The show map is immutable after submission; the order only needs the seat/section
        // snapshot. MapVersionId is intentionally not captured.
        var seatAllocations = new List<SeatAllocationDraft>(seatDrafts.Count);
        if (seatDrafts.Count > 0)
        {
            var showMap = await _catalogShowMap.GetShowMapAsync(hold.ShowId, ct);
            if (showMap is null)
                return Fail(BookingErrorCode.InventoryUnavailable,
                    "Show has no show map; reserved seats cannot be allocated.");

            foreach (var (ticketTypeId, seat) in seatDrafts)
            {
                if (!ticketTypes.TryGetValue(ticketTypeId, out var ticketType))
                    return Fail(BookingErrorCode.TicketTypeNotFound, "Seat ticket type is not available.");

                if (ticketType.SeatMapSectionId is not { } sectionId)
                    return Fail(BookingErrorCode.InventoryUnavailable,
                        "Reserved seat has no map section; refusing to create an order without a seat snapshot.");

                var layout = showMap.GetSectionLayout(sectionId);
                if (layout?.Type != MapSectionType.Seated
                    || !layout.Seats.Any(s => s.SeatDefinitionId == seat.SeatDefinitionId))
                    return Fail(BookingErrorCode.InventoryUnavailable,
                        "Inventory seat does not belong to an active seat in this show's ticket section.");

                seatAllocations.Add(new SeatAllocationDraft(
                    ticketTypeId, seat.InventoryUnitId, seat.SeatLabel, sectionId));
            }
        }

        var policy = await feePolicies.GetActiveForCurrencyAsync(currency!, dbNow, ct);
        if (policy is null)
            return Fail(BookingErrorCode.FeePolicyUnavailable,
                $"No active fee policy supports currency '{currency}'.");

        var fee = FeePolicyCalculator.Calculate(policy, amount, currency!);
        // Payout is scheduled per order and supports positive transfers only. Do not create
        // a negative payable until the platform has a debt collection/netting ledger.
        if (fee.OrganizerPayableMinor < 0)
            return Fail(BookingErrorCode.FeeExceedsTicketSubtotal,
                "The organizer fee and VAT exceed the ticket subtotal; this order cannot be checked out.");

        return new PricedOrder(amount, currency!, items, catalogSnapshot, seatAllocations, fee, null, null);
    }

    private static PricedOrder Fail(BookingErrorCode code, string message) =>
        new(0, string.Empty, [], null, [], null!, code, message);

    private static string? FormatVenueAddress(TicketTypeValidationDto snapshot)
    {
        var parts = new[]
        {
            snapshot.VenueAddressDetail,
            snapshot.VenueWard,
            snapshot.VenueDistrict,
            snapshot.VenueProvince
        }.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim());
        var address = string.Join(", ", parts);
        return address.Length == 0 ? null : address;
    }
}
