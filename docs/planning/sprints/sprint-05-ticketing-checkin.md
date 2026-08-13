# Sprint 05 — Ticketing và check-in online

**Trạng thái:** Forecast  
**Outcome:** Paid order phát hành đúng số ticket, customer xem QR và staff check-in online atomic.

## Điều kiện đầu vào

- Reliable `OrderPaid` outbox/inbox.
- Ticket token/signing/key rotation design Ready.
- Check-in permission/event assignment Ready.
- Email delivery decision nếu thuộc scope demo.

## Phạm vi dự kiến

- Idempotent ticket issuance.
- Ticket wallet/detail/QR opaque signed token.
- Check-in API, staff UI/scanner camera baseline.
- Accepted/already-used/wrong-event/revoked results.
- Atomic first-use và supervisor undo policy nếu approved.
- Issuance/check-in telemetry/runbooks.

## Ngoài phạm vi

- Offline/LAN sync và dynamic TOTP QR.
- Wallet passes/transfer.

## Demo

VNPAY Paid order → tickets → customer QR → một check-in accepted; request thứ hai rejected already-used.

## Exit criteria

- Duplicate `OrderPaid` không tạo ticket trùng.
- Concurrent check-in chỉ một Accepted.
- Authorization/signing/threat tests pass.
- Sprint 06 reserved inventory/map identity Ready.

