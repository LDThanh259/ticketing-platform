import { useEffect, useState } from 'react';

export function FixedPlugin() {
  const [dark, setDark] = useState(
    () => (document.documentElement.dataset.theme ?? 'dark') === 'dark'
  );

  useEffect(() => {
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  }, [dark]);

  return (
    <button
      type="button"
      className="ui-fixed-plugin"
      aria-label={dark ? 'Switch to light mode' : 'Switch to dark mode'}
      title={dark ? 'Switch to light mode' : 'Switch to dark mode'}
      onClick={() => setDark((value) => !value)}
    >
      {dark ? '🌙' : '☀️'}
    </button>
  );
}
