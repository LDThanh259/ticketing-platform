import { useAccountLanguage } from './AccountSettingsContext';

export function AccountDevicesPage() {
  const { messages } = useAccountLanguage();
  const copy = messages.devices;

  return (
    <main className="account-settings-page" aria-labelledby="account-devices-title">
      <header className="account-page-heading">
        <span className="account-eyebrow">{messages.common.account}</span>
        <h1 id="account-devices-title">{copy.title}</h1>
        <p>{copy.description}</p>
      </header>
      <section className="account-surface account-coming-soon" aria-labelledby="account-devices-soon-title">
        <div>
          <h2 id="account-devices-soon-title">{copy.emptyTitle}</h2>
          <p>{copy.emptyDescription}</p>
        </div>
      </section>
    </main>
  );
}
