import { FormEvent, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../shared/apiClient.v2';
import './payment.css';

type AttemptResponse = {
  attemptId: string;
  provider: string;
  providerReference: string;
  status: string;
  // null khi attempt không còn dùng được — server KHÔNG bao giờ bịa URL.
  redirectUrl: string | null;
};

export function PayPalPaymentTestPage() {
  const [orderId, setOrderId] = useState('');
  const [key, setKey] = useState<string>(() => crypto.randomUUID());
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setLoading(true);
    setError('');
    try {
      const response = await apiFetch<AttemptResponse>('/api/payments/paypal/attempts', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'Idempotency-Key': key },
        body: JSON.stringify({ orderId }),
      });
      if (!response.redirectUrl) {
        setError(
          `Attempt is ${response.status} and has no approval URL to continue. Read the order status instead.`,
        );
        setLoading(false);
        return;
      }
      window.location.assign(response.redirectUrl);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'PayPal checkout failed');
      setLoading(false);
    }
  }

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">PayPal sandbox</p>
        <h1>Pay with PayPal</h1>
        <p className="payment-muted">The amount and currency come from the order on the server.</p>
        <form onSubmit={submit} className="payment-form">
          <label>
            Pending payment order ID
            <input value={orderId} onChange={(event) => setOrderId(event.target.value)} placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" required />
          </label>
          <label>
            Idempotency key
            <input value={key} onChange={(event) => setKey(event.target.value)} required />
          </label>
          <div className="payment-actions">
            <button type="submit" disabled={loading}>{loading ? 'Opening PayPal...' : 'Continue to PayPal'}</button>
            <button type="button" className="payment-secondary" onClick={() => setKey(crypto.randomUUID())}>New key</button>
          </div>
        </form>
        {error && <p className="payment-error">{error}</p>}
        <div className="payment-actions">
          <Link to="/payment/test">VNPay test</Link>
          <Link to="/">Back home</Link>
        </div>
      </section>
    </main>
  );
}
