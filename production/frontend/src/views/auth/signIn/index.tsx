import { useState } from 'react';
import { Default } from '../../../layouts/auth/Default';
import { InputField } from '../../../components/fields/InputField';
import { SwitchField } from '../../../components/fields/SwitchField';

export default function SignIn() {
  const [showPassword, setShowPassword] = useState(false);
  const [remember, setRemember] = useState(true);

  return (
    <Default
      eyebrow="Ticketing Platform"
      title="Sign in to Identity Admin"
      subtitle="Enter your email and password. Authentication is delegated to Keycloak via the BFF."
    >
      <div className="auth-stack">
        <h2>Sign In</h2>
        <InputField label="Email" type="email" placeholder="admin@example.com" required />
        <div>
          <label className="form-label" htmlFor="signin-password">
            Password
          </label>
          <div className="password-field">
            <input
              id="signin-password"
              className="form-input"
              type={showPassword ? 'text' : 'password'}
              placeholder="Min. 8 characters"
              required
            />
            <button
              type="button"
              className="password-toggle"
              aria-label={showPassword ? 'Hide password' : 'Show password'}
              onClick={() => setShowPassword((value) => !value)}
            >
              {showPassword ? '🙈' : '👁️'}
            </button>
          </div>
        </div>
        <SwitchField
          id="remember-login"
          label="Keep me logged in"
          checked={remember}
          onChange={setRemember}
        />
        <button
          type="button"
          className="btn btn-primary"
          style={{ width: '100%', minHeight: '44px' }}
          onClick={() => alert('Sign in redirects to Keycloak via BFF (demo view)')}
        >
          Sign In
        </button>
      </div>
    </Default>
  );
}
