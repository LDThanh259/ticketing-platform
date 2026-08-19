export const progressStyles = {
  components: {
    Progress: {
      baseStyle: {
        track: { bg: 'whiteAlpha.100' },
        filledTrack: {
          bg: 'brand.500',
          borderRadius: '20px',
        },
      },
      variants: {
        table: {
          filledTrack: {
            bg: 'brand.500',
          },
        },
      },
    },
  },
};
