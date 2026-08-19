export const badgeStyles = {
  components: {
    Badge: {
      baseStyle: {
        borderRadius: '10px',
        fontWeight: '500',
      },
      variants: {
        brand: { bg: 'brand.500', color: 'white' },
        outline: { border: '1px solid', borderColor: 'gray.400', color: 'gray.500' },
      },
    },
  },
};
