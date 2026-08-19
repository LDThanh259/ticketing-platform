export const buttonStyles = {
  components: {
    Button: {
      baseStyle: {
        fontWeight: '500',
        borderRadius: '16px',
      },
      variants: {
        brand: {
          bg: 'brand.500',
          color: 'white',
          _hover: { bg: 'brand.400' },
          _active: { bg: 'brand.600' },
        },
        dark: {
          bg: 'navy.900',
          color: 'white',
          _hover: { bg: 'navy.800' },
        },
        noEffects: {
          _hover: { bg: 'transparent' },
          _active: { bg: 'transparent' },
        },
      },
    },
  },
};
