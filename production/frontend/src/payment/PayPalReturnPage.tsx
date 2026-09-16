import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { apiFetch } from '../shared/apiClient.v2';
import './payment.css';

export function PayPalReturnPage() {
  const [params] = useSearchParams();
  const cancelled = window.location.pathname.endsWith('/cancel');
  const token = params.get('token');
  const [captureStatus, setCaptureStatus] = useState('');

  useEffect(() => {
    if (cancelled || !token) return;
    apiFetch<{ status: string }>('/api/payments/paypal/capture', {
      method: 'POST',
      body: JSON.stringify({ orderToken: token }),
    })
      .then((result) => setCaptureStatus(`Capture requested: ${result.status}. Waiting for verified webhook.`))
      .catch(() => setCaptureStatus('Capture request failed. Check the payment attempt and PayPal webhook logs.'));
  }, [cancelled, token]);

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">PayPal sandbox</p>
        <h1>{cancelled ? 'Payment cancelled' : 'Payment approval returned'}</h1>
        <p className="payment-muted">
          {cancelled
            ? 'No payment was confirmed.'
            : captureStatus || 'Requesting capture. The verified PayPal webhook is the source of truth.'}
        </p>
        <dl className="payment-fields">
          <div><dt>PayPal order token</dt><dd>{params.get('token') ?? '-'}</dd></div>
          <div><dt>Payer ID</dt><dd>{params.get('PayerID') ?? '-'}</dd></div>
        </dl>
        <div className="payment-actions">
          <Link to="/payment/paypal">Back to PayPal test</Link>
          <Link to="/">Back home</Link>
        </div>
      </section>
    </main>
  );
}
