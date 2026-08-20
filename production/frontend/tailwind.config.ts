import type { Config } from 'tailwindcss'

export default {
  darkMode: 'class',
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        // Dark theme surfaces
        base: {
          DEFAULT: '#0d0f10',
          light: '#111315',
          card: '#1a1c1e',
          cardhover: '#222528',
        },
        // Brand green
        brand: {
          DEFAULT: '#00e676',
          dark: '#1fd15a',
          deep: '#00c853',
          header: '#0e3d2f',
          headerlight: '#14543f',
          dim: '#0a2a21',
        },
        blue: {
          brand: '#00b0ff',
        },
        muted: 'var(--tbx-muted)',
        // ---- --tbx-* design tokens (official, dark/green, Home sync) ----
        bg: 'var(--tbx-bg)',
        surface: 'var(--tbx-surface)',
        'surface-elevated': 'var(--tbx-surface-elevated)',
        accent: {
          DEFAULT: 'var(--tbx-accent)',
          600: 'var(--tbx-accent-600)',
          700: 'var(--tbx-accent-700)',
          soft: 'var(--tbx-accent-soft)',
        },
        ink: 'var(--tbx-ink)',
        dim: 'var(--tbx-dim)',
        border: 'var(--tbx-border)',
      },
      fontFamily: {
        sans: [
          '"Be Vietnam Pro"',
          'Inter',
          'Roboto',
          'system-ui',
          '-apple-system',
          'Segoe UI',
          'sans-serif',
        ],
      },
      borderRadius: {
        DEFAULT: 'var(--tbx-radius)',
        card: '12px',
        full: 'var(--tbx-radius-full)',
      },
      boxShadow: {
        card: '0 4px 20px rgba(0, 0, 0, 0.35)',
        cardhover: '0 10px 30px rgba(0, 0, 0, 0.5)',
        glow: '0 0 24px rgba(0, 230, 118, 0.25)',
      },
      maxWidth: {
        page: '1200px',
      },
    },
  },
  plugins: [],
} satisfies Config
