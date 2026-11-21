import type { Config } from 'tailwindcss'

export default {
  darkMode: 'class',
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        // Dark theme surfaces
        light: {
          DEFAULT: 'rgb(var(--tbx-bg-light-rgb) / <alpha-value>)',
        },
        // Brand green
        brand: {
          DEFAULT: 'rgb(var(--tbx-accent-rgb) / <alpha-value>)',
          dark: 'rgb(var(--tbx-accent-600-rgb) / <alpha-value>)',
          deep: 'rgb(var(--tbx-accent-700-rgb) / <alpha-value>)',
          header: 'var(--tbx-header)',
          headerlight: 'var(--tbx-header-light)',
          dim: 'var(--tbx-header-deep)',
        },
        blue: {
          brand: 'var(--tbx-info)',
        },
        muted: 'rgb(var(--tbx-muted-rgb) / <alpha-value>)',
        // ---- --tbx-* design tokens (official, dark/green, Home sync) ----
        bg: 'rgb(var(--tbx-bg-rgb) / <alpha-value>)',
        surface: 'var(--tbx-surface)',
        'surface-elevated': 'var(--tbx-surface-elevated)',
        accent: {
          DEFAULT: 'rgb(var(--tbx-accent-rgb) / <alpha-value>)',
          600: 'rgb(var(--tbx-accent-600-rgb) / <alpha-value>)',
          700: 'rgb(var(--tbx-accent-700-rgb) / <alpha-value>)',
          soft: 'var(--tbx-accent-soft)',
        },
        ink: 'rgb(var(--tbx-ink-rgb) / <alpha-value>)',
        dim: 'rgb(var(--tbx-dim-rgb) / <alpha-value>)',
        border: 'var(--tbx-border)',
      },
      // Nền tối Lookback: đặt ở `backgroundColor` chứ KHÔNG phải `colors`.
      // Một màu tên `base` trong `colors` khiến Tailwind sinh `.text-base{color:...}`
      // đè lên font-size `text-base` → mọi `<span className="text-base">` hoá chữ đen.
      backgroundColor: {
        base: {
          DEFAULT: 'rgb(var(--tbx-bg-rgb) / <alpha-value>)',
          light: 'rgb(var(--tbx-bg-light-rgb) / <alpha-value>)',
          card: 'rgb(var(--tbx-surface-rgb) / <alpha-value>)',
          cardhover: 'rgb(var(--tbx-surface-elevated-rgb) / <alpha-value>)',
        },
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
        card: 'var(--tbx-shadow)',
        cardhover: 'var(--tbx-shadow-lg)',
        glow: 'var(--tbx-glow)',
      },
      maxWidth: {
        page: '1200px',
      },
    },
  },
  plugins: [],
} satisfies Config
