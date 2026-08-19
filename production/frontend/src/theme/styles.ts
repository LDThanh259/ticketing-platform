export interface ThemeColors {
  brand: Record<number, string>;
  brandScheme: Record<number, string>;
  brandTabs: Record<number, string>;
  secondaryGray: Record<number, string>;
  red: Record<number, string>;
  blue: Record<number, string>;
  orange: Record<number, string>;
  green: Record<number, string>;
  navy: Record<number, string>;
  gray: Record<number, string>;
}

export const colors: ThemeColors = {
  brand: {
    100: '#E9E3FF',
    200: '#422AFB',
    300: '#422AFB',
    400: '#7551FF',
    500: '#422AFB',
    600: '#3311DB',
    700: '#02044A',
    800: '#190793',
    900: '#11047A',
  },
  brandScheme: {
    100: '#E9E3FF',
    200: '#7551FF',
    300: '#7551FF',
    400: '#7551FF',
    500: '#422AFB',
    600: '#3311DB',
    700: '#02044A',
    800: '#190793',
    900: '#02044A',
  },
  brandTabs: {
    100: '#E9E3FF',
    200: '#422AFB',
    300: '#422AFB',
    400: '#422AFB',
    500: '#422AFB',
    600: '#3311DB',
    700: '#02044A',
    800: '#190793',
    900: '#02044A',
  },
  secondaryGray: {
    100: '#E0E5F2',
    200: '#E1E9F8',
    300: '#F4F7FE',
    400: '#E9EDF7',
    500: '#8F9BBA',
    600: '#A3AED0',
    700: '#707EAE',
    800: '#707EAE',
    900: '#1B2559',
  },
  red: {
    100: '#FEEFEE',
    500: '#EE5D50',
    600: '#E31A1A',
  },
  blue: {
    50: '#EFF4FB',
    500: '#3965FF',
  },
  orange: {
    100: '#FFF6DA',
    500: '#FFB547',
  },
  green: {
    100: '#E6FAF5',
    500: '#01B574',
  },
  navy: {
    50: '#d0dcfb',
    100: '#aac0fe',
    200: '#a3b9f8',
    300: '#728fea',
    400: '#3652ba',
    500: '#1b3bbb',
    600: '#24388a',
    700: '#1B254B',
    800: '#111c44',
    900: '#0b1437',
  },
  gray: {
    100: '#FAFCFE',
  },
};

export const globalStyles = {
  colors,
  styles: {
    global: {
      body: {
        overflowX: 'hidden',
        fontFamily: 'DM Sans, system-ui, -apple-system, sans-serif',
        letterSpacing: '-0.5px',
      },
    },
  },
};

const CUSTOM_PROPERTIES: Record<string, string> = {
  '--brand-500': colors.brand['500'],
  '--brand-400': colors.brand['400'],
  '--brand-600': colors.brand['600'],
  '--brand-200': colors.brand['200'],
  '--navy-700': colors.navy['700'],
  '--navy-800': colors.navy['800'],
  '--navy-900': colors.navy['900'],
  '--secondary-gray-600': colors.secondaryGray['600'],
  '--secondary-gray-700': colors.secondaryGray['700'],
  '--secondary-gray-900': colors.secondaryGray['900'],
  '--secondary-gray-300': colors.secondaryGray['300'],
  '--green-500': colors.green['500'],
  '--red-500': colors.red['500'],
  '--orange-500': colors.orange['500'],
};

/** Inject the template palette as CSS custom properties on :root. */
export function injectGlobalStyles(): void {
  const root = document.documentElement;
  Object.entries(CUSTOM_PROPERTIES).forEach(([property, value]) => {
    root.style.setProperty(property, value);
  });
}
