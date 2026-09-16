import { FormEvent, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../shared/apiClient.v2';
import './payment.css';

type AttemptResponse = {
  attemptId: string;
  redirectUrl: string;
};

export function PaymentTestPage() {
  const [orderId, setOrderId] = useState('');
  const [key, setKey] = useState<string>(() => crypto.randomUUID());
  const [result, setResult] = useState<AttemptResponse | null>(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setLoading(true);
    setError('');
    setResult(null);
    try {
      const response = await apiFetch<AttemptResponse>('/api/payments/attempts', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'Idempotency-Key': key },
        body: JSON.stringify({ orderId }),
      });
      setResult(response);
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'Payment attempt failed');
    } finally {
      setLoading(false);
    }
  }

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">Local sandbox</p>
        <h1>Create VNPay attempt</h1>
        <p className="payment-muted">The amount and currency are read from the order on the server.</p>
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
            <button type="submit" disabled={loading}>{loading ? 'Creating...' : 'Create attempt'}</button>
            <button type="button" className="payment-secondary" onClick={() => setKey(crypto.randomUUID())}>New key</button>
          </div>
        </form>
        {error && <p className="payment-error">{error}</p>}
        {result && (
          <div className="payment-result">
            <strong>Attempt created: {result.attemptId}</strong>
            <a href={result.redirectUrl}>Open VNPay sandbox</a>
            <code>{result.redirectUrl}</code>
          </div>
        )}
        <Link to="/">Back home</Link>
        <Link to="/payment/paypal">PayPal sandbox</Link>
      </section>
    </main>
  );
}
