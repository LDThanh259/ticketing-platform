import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';

export type OrganizerLocale = 'vi' | 'en';

interface OrganizerLocaleValue {
  locale: OrganizerLocale;
  setLocale: (locale: OrganizerLocale) => void;
}

const OrganizerLocaleContext = createContext<OrganizerLocaleValue | null>(null);
const LANGUAGE_KEY = 'ticketbox.account.locale';

function initialLocale(): OrganizerLocale {
  try {
    const saved = window.localStorage.getItem(LANGUAGE_KEY);
    if (saved === 'vi' || saved === 'en') return saved;
  } catch {
    // Fall back to the browser language when storage is unavailable.
  }
  return navigator.language.toLowerCase().startsWith('en') ? 'en' : 'vi';
}

export function OrganizerLocaleProvider({ children }: { children: ReactNode }) {
  const [locale, setLocale] = useState<OrganizerLocale>(initialLocale);
  useEffect(() => {
    try {
      window.localStorage.setItem(LANGUAGE_KEY, locale);
    } catch {
      // Keep the selection for this session if storage is unavailable.
    }
  }, [locale]);
  return (
    <OrganizerLocaleContext.Provider value={{ locale, setLocale }}>
      {children}
    </OrganizerLocaleContext.Provider>
  );
}

export function useOrganizerLocale(): OrganizerLocaleValue {
  return useContext(OrganizerLocaleContext) ?? { locale: 'vi', setLocale: () => {} };
}
