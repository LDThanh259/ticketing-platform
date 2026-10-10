# Payment manual review

## Ownership and response

The Payments on-call operator owns the queue. Acknowledge new items within 15 minutes and record a next action within 60 minutes. Escalate provider disputes and externally reversed or refunded payments to Finance immediately. Keep the payment exception open until a provider response or an approved business decision is recorded.

The queue is measured by `payment_manual_review_count` and `payment_manual_review_oldest_age`. Critical alerts fire when the oldest item exceeds five minutes; inspect the admin payment exception queue and this runbook.

## Triage by exception

### `AmountMismatch`

Compare the order amount and currency with the verified provider capture, using minor units. Check the provider reference and capture reference before taking action. Do not mark the order paid while the amount or currency differs. Record whether the provider or the order needs correction; use the linked capture reference if a refund is approved.

### `LateSuccessRefundPending`

Confirm the provider capture, hold expiry, and current inventory state. If the order cannot be fulfilled, follow the approved refund policy and verify the refund against that attempt's capture. Automatic late-success refunds are disabled by default. Do not mark the order paid or refunded from a browser return or an unverified provider response.

### `RefundPendingProviderConfirmation`

If a provider refund reference exists, query that reference and verify the returned amount and currency. If the first refund request timed out before returning a reference, allow reconciliation to retry with the stored `ProviderRequestId`; PayPal idempotency makes that the same logical refund. Do not submit a second refund with a new request key. Resolve the exception only after the provider confirms the result.

### `ProviderDispute` or `ReversedOrRefundedExternally`

Verify the saved event against the PayPal dashboard and the capture. Record the dispute or reversal outcome and contact Finance. Ticket revocation remains an operator decision; do not change ticket validity until the approved policy is applied.

## Evidence to record

Record the provider event or refund reference, payment attempt and order IDs, amount and currency, operator, decision, and timestamp. Never copy credentials, webhook signatures, approval URLs, or unfiltered provider payloads into notes.
