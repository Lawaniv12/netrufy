/** @type {import('tailwindcss').Config} */
// Colours, radii and shadows read the CSS variables in src/styles.scss,
// so the design tokens live in one place.
module.exports = {
  content: ['./src/**/*.{html,ts}'],
  theme: {
    extend: {
      colors: {
        slate: {
          50: 'var(--surface-soft)',
          100: '#eef2ef',
          200: 'var(--line)',
          300: 'var(--line-strong)',
          400: 'var(--subtle)',
          500: 'var(--muted)',
          600: '#4f5c56',
          700: 'var(--ink-2)',
          800: '#232f2a',
          900: 'var(--ink)',
        },
        brand: {
          950: 'var(--brand-950)',
          900: 'var(--brand-900)',
          DEFAULT: 'var(--brand)',
          800: 'var(--brand)',
          700: 'var(--brand-700)',
          600: 'var(--brand-600)',
          200: 'var(--brand-200)',
          100: 'var(--brand-100)',
          50: 'var(--brand-50)',
        },
        lime: {
          DEFAULT: 'var(--lime)',
          50: 'var(--lime-50)',
        },
        netrust: {
          ink: 'var(--ink)',
          muted: 'var(--muted)',
          green: 'var(--brand-700)',
          coral: 'var(--coral)',
          paper: 'var(--paper)',
          surface: 'var(--surface)',
          line: 'var(--line)',
          blue: 'var(--blue)',
          'blue-wash': 'var(--blue-50)',
          lime: 'var(--lime)',
        },
      },
      fontFamily: {
        sans: ['Plus Jakarta Sans', 'ui-sans-serif', 'system-ui', 'Segoe UI', 'sans-serif'],
        display: ['Plus Jakarta Sans', 'ui-sans-serif', 'system-ui', 'Segoe UI', 'sans-serif'],
        accent: ['Instrument Serif', 'Georgia', 'serif'],
      },
      borderRadius: {
        sm: '6px',
        DEFAULT: '8px',
        md: '10px',
        lg: '12px',
        xl: '16px',
        '2xl': '20px',
        '3xl': '28px',
      },
      boxShadow: {
        xs: 'var(--shadow-xs)',
        sm: 'var(--shadow-sm)',
        DEFAULT: 'var(--shadow-sm)',
        md: 'var(--shadow-md)',
        lg: 'var(--shadow-lg)',
        xl: 'var(--shadow-lg)',
        '2xl': '0 32px 64px -16px rgba(11, 38, 32, 0.32)',
      },
      maxWidth: {
        content: 'var(--content-width)',
      },
    },
  },
  plugins: [],
};
