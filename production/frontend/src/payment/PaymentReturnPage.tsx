import { useSearchParams } from 'react-router-dom';
import './payment.css';

export function PaymentReturnPage() {
  const [params] = useSearchParams();
  const fields = ['vnp_ResponseCode', 'vnp_TransactionStatus', 'vnp_TxnRef', 'vnp_TransactionNo', 'vnp_Amount'];

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">VNPay return</p>
        <h1>Payment provider response</h1>
        <p className="payment-muted">This browser return is informational. The server IPN is the source of truth.</p>
        <dl className="payment-fields">
          {fields.map((field) => <div key={field}><dt>{field}</dt><dd>{params.get(field) ?? '-'}</dd></div>)}
        </dl>
        <a href="/payment/test">Back to payment test</a>
      </section>
    </main>
  );
}
