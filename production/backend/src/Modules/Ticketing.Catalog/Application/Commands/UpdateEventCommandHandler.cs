using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog.Application.Commands;

/// <summary>
/// Sửa thông tin Event — chỉ khi Event còn Draft và thuộc organizer hiện tại.
/// </summary>
public sealed class UpdateEventCommandHandler
{
    private readonly ICatalogRepository _repository;
    private readonly IMediaReader _mediaReader;
    private readonly IEventTransactionProbe _transactionProbe;
    private readonly ShowMapService? _showMaps;
    private readonly ILogger<UpdateEventCommandHandler> _logger;
    private readonly EventScope _scope;

    public UpdateEventCommandHandler(
        ICatalogRepository repository,
        IMediaReader mediaReader,
        IEventTransactionProbe transactionProbe,
        ILogger<UpdateEventCommandHandler> logger,
        ShowMapService? showMaps = null,
        EventScope? scope = null)
    {
        _repository = repository;
        _scope = scope ?? EventScope.Legacy(repository);
        _showMaps = showMaps;
        _mediaReader = mediaReader;
        _transactionProbe = transactionProbe;
        _logger = logger;
    }

    public async Task<Event> HandleAsync(UpdateEventCommand command, Guid organizerId, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var rawCategorySlugs = command.CategorySlugs;
        var categorySlugs = rawCategorySlugs
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .Select(slug => slug.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (categorySlugs.Length != rawCategorySlugs.Count(slug => !string.IsNullOrWhiteSpace(slug)))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Duplicate category slugs are not allowed.");
        if (categorySlugs.Any(slug => !CategoryCatalog.IsValidSlug(slug)))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "One or more category slugs are unknown.");
        }
        var categories = await _repository.GetCategoriesBySlugsAsync(categorySlugs, ct);
        if (categories.Count != categorySlugs.Length)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "One or more category slugs are inactive or unknown.");

        var (eventAggregate, grant) = await _scope.LoadAsync(
            command.EventId, organizerId, command.OrganizationId, EventPermissions.Update, ct);
        // H3: tài khoản nhận tiền chỉ đổi được khi có event.payout.update. Người không có quyền
        // gửi kèm giá trị cũ (hoặc bỏ trống) thì giữ nguyên; gửi giá trị khác thì 403.
        var canUpdatePayout = await _scope.CanAsync(eventAggregate.Id, organizerId, EventPermissions.PayoutUpdate, ct);
        if (!canUpdatePayout && PayoutChanged(eventAggregate, command))
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Updating the payout account requires event.payout.update.");

        // Chặn đổi currency TRƯỚC khi đụng bất kỳ thứ gì khác: nếu không, một request
        // vừa đổi vừa sửa sẽ báo lỗi bên dưới sau khi đã lộ ra trạng thái khác.
        //
        // Khác Create, ở đây OMIT nghĩa là "giữ nguyên" chứ không phải "về VND" — nếu
        // không, mọi lần sửa tiêu đề của một sự kiện USD sẽ âm thầm đổi đơn vị tiền.
        // `EventCurrencyPolicy.Resolve` là CÙNG hàm Create dùng, nên mã lạ luôn ra cùng
        // mã lỗi (EventCurrencyNotSupported) thay vì rơi xuống ArgumentException của
        // aggregate và bị đổi thành một mã 1001 chung chung.
        string? requestedCurrency = null;
        if (!string.IsNullOrWhiteSpace(command.Currency))
        {
            requestedCurrency = EventCurrencyPolicy.Resolve(command.Currency);
            if (!string.Equals(requestedCurrency, eventAggregate.Currency, StringComparison.Ordinal))
            {
                await EnsureCurrencyChangeAllowedAsync(
                    eventAggregate.Shows.Select(s => s.Id).ToArray(), ct);
            }
        }

        if (command.BannerMediaId is null)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                "Banner media is required.");
        }

        var bannerExists = await _mediaReader.ExistsImageAsync(
            command.BannerMediaId.Value,
            "Catalog",
            organizerId,
            command.OrganizationId,
            ownerEntityId: eventAggregate.Id,
            cancellationToken: ct);
        if (!bannerExists)
        {
            throw new ValidationException(
                BusinessErrorCodes.MediaBannerNotFound,
                $"Banner media {command.BannerMediaId} does not exist or is not ready.");
        }

        foreach (var mediaId in new[] { command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            if (!await _mediaReader.ExistsImageAsync(
                    mediaId,
                    "Catalog",
                    organizerId,
                    command.OrganizationId,
                    ownerEntityId: eventAggregate.Id,
                    cancellationToken: ct))
            {
                throw new ValidationException(
                    BusinessErrorCodes.MediaBannerNotFound,
                    $"Media {mediaId} does not exist, is not ready, or is not an image.");
            }
        }

        Venue? venue = null;
        if (command.Mode == Domain.Enums.EventMode.Offline && command.VenueId is not null)
        {
            venue = await _repository.GetVenueByIdAsync(command.VenueId.Value, ct);
            // Q10: flag bật thì mọi địa điểm của tổ chức sở hữu dùng được; tắt thì chỉ của người tạo như cũ.
            if (venue is null || venue.OrganizationId != command.OrganizationId
                || (!_scope.MembershipEnabled && venue.OrganizerId != organizerId))
            {
                throw new ValidationException(
                    BusinessErrorCodes.VenueNotFound,
                    $"Venue {command.VenueId} does not exist.");
            }
        }

        Event? updatedAggregate = null;
        await _repository.CommitEventAsync(
            command.EventId,
            eventAggregate.VenueId,
            async current =>
            {
                grant.Ensure(current);
                if (!canUpdatePayout && PayoutChanged(current, command))
                    throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Updating the payout account requires event.payout.update.");
                if (current.Status != Domain.Enums.EventStatus.Draft)
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Only draft events can be edited.");
                try
                {
                    var venueChanged = current.VenueId != command.VenueId;
                    if (_showMaps is not null && (current.VenueId != command.VenueId || current.Mode != command.Mode))
                        await _showMaps.ResetForVenueChangeAsync(current, ct);
                    current.UpdateDetails(
                        command.Title, command.Description, categorySlugs.FirstOrDefault(), command.Mode,
                        command.VenueId, command.BannerMediaId, command.BannerMobileMediaId,
                        command.DeliveryMode, command.RefundPolicy, command.SupportContactName,
                        command.SupportContactPhone, command.SeoKeywords,
                        canUpdatePayout ? command.BankName : current.BankName,
                        canUpdatePayout ? command.BankAccountNumber : current.BankAccountNumber,
                        canUpdatePayout ? command.BankAccountHolder : current.BankAccountHolder,
                        canUpdatePayout ? command.BankBranch : current.BankBranch,
                        command.OrganizerName, command.OrganizerInfo, command.OrganizerLogoMediaId,
                        command.StartAt, command.EndAt,
                        isFeatured: command.IsFeatured ?? current.IsFeatured,
                        currency: requestedCurrency);
                    current.SetCategories(await _repository.GetCategoriesBySlugsAsync(categorySlugs, ct));
                    current.CaptureVenueDetails(venue);
                    // Đổi địa điểm mà không ghi đè thì theo múi giờ địa điểm mới.
                    current.SetTimeZone(command.TimeZone ?? (venueChanged ? venue?.TimeZone : null));
                    if (command.VenueSnapshot is { } snapshot)
                    {
                        if (command.Mode != Domain.Enums.EventMode.Offline || snapshot.Id != current.VenueId)
                            throw new ArgumentException("Venue snapshot must match the offline event venue.");
                        current.UpdateVenueDetails(snapshot.Name, snapshot.Province, snapshot.District,
                            snapshot.Ward, snapshot.AddressDetail);
                    }
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, ex.Message);
                }
                updatedAggregate = current;
            },
            (_, _, _) => Task.CompletedTask,
            ct,
            targetVenueId: command.VenueId);
        eventAggregate = updatedAggregate ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");
        foreach (var mediaId in new[] { command.BannerMediaId, command.BannerMobileMediaId, command.OrganizerLogoMediaId }.OfType<Guid>())
        {
            await _mediaReader.AttachOwnerAsync(
                mediaId,
                "Catalog",
                eventAggregate.Id,
                organizerId,
                command.OrganizationId,
                ct);
        }

        _logger.LogInformation("Catalog event {EventId} updated by organizer {OrganizerId}.",
            eventAggregate.Id, organizerId);
        return eventAggregate;
    }

    /// <summary>Giá trị gửi lên khác giá trị đang lưu; bỏ trống (null) nghĩa là giữ nguyên.</summary>
    internal static bool PayoutChanged(Event current, UpdateEventCommand command) =>
        Differs(command.BankName, current.BankName)
        || Differs(command.BankAccountNumber, current.BankAccountNumber)
        || Differs(command.BankAccountHolder, current.BankAccountHolder)
        || Differs(command.BankBranch, current.BankBranch);

    private static bool Differs(string? requested, string? stored) =>
        requested is not null && !string.Equals(requested.Trim(), stored?.Trim() ?? string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// Không cho đổi currency khi sự kiện đã có order/payment.
    ///
    /// <para>Order chụp <c>AmountMinor</c> + <c>Currency</c> tại thời điểm checkout và
    /// payment/webhook/refund đối soát đúng hai giá trị đó. Đổi currency của event sau đó
    /// sẽ làm các giao dịch cũ hiển thị sai đơn vị — nên chặn trước khi ghi.</para>
    ///
    /// <para><b>Fail closed.</b> Probe hỏng (DB Booking không đọc được) thì coi như ĐÃ
    /// có giao dịch và từ chối. Bánh an toàn là phía bảo toàn tiền: một lần từ chối
    /// nhầm thì organizer thử lại, còn một lần cho qua thì tiền thật bị ghi sai vĩnh
    /// viễn. Phạm vi của việc chặn chỉ là ĐỔI CURRENCY — phần còn lại của event vẫn cập
    /// nhật bình thường, vì vậy probe lỗi không làp đầy cả request.</para>
    /// </summary>
    private async Task EnsureCurrencyChangeAllowedAsync(IReadOnlyCollection<Guid> showIds, CancellationToken ct)
    {
        bool hasTransactions;
        try
        {
            hasTransactions = await _transactionProbe.HasTransactionsAsync(showIds, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(
                ex,
                "Could not determine whether event shows [{ShowIds}] have transactions; refusing the currency change.",
                string.Join(", ", showIds));
            throw new ConflictException(
                BusinessErrorCodes.EventCurrencyChangeLocked,
                "Event currency cannot be verified as safe to change right now. Try again shortly.");
        }

        if (hasTransactions)
        {
            _logger.LogWarning(
                "Refusing currency change on shows [{ShowIds}]: they already have orders or payments.",
                string.Join(", ", showIds));
            throw new ConflictException(
                BusinessErrorCodes.EventCurrencyChangeLocked,
                EventCurrencyPolicy.ChangeBlockedMessage);
        }
    }
}
