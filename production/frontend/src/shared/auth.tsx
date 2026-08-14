import React, { createContext, useContext, useMemo, useState } from 'react';

interface AuthState {
  accessToken: string | null;
  isAuthenticated: boolean;
  login: () => void;
  logout: () => void;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [accessToken, setAccessToken] = useState<string | null>(null);

  const value = useMemo<AuthState>(() => ({
    accessToken,
    isAuthenticated: accessToken !== null,
    login: () => {
      // Redirect to backend auth login endpoint which handles OIDC redirect
      const returnUrl = encodeURIComponent(window.location.href);
      window.location.href = `/auth/login?returnUrl=${returnUrl}`;
    },
    logout: async () => {
      try {
        await fetch('/auth/logout', { method: 'POST' });
      } catch (e) {
        // ignore
      }
      setAccessToken(null);
    },
  }), [accessToken]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider');
  }

  return value;
}
