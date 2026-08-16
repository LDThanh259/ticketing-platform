export const inputStyles = {
  components: {
    Input: {
      baseStyle: {
        field: {
          fontWeight: '400',
          borderRadius: '8px',
        },
      },
      variants: {
        auth: {
          field: {
            bg: 'transparent',
            border: '1px solid',
            borderColor: 'secondaryGray.100',
            color: 'secondaryGray.900',
            _placeholder: { color: 'secondaryGray.500' },
          },
        },
        mini: {
          field: {
            bg: 'secondaryGray.300',
            border: 'none',
            color: 'navy.900',
          },
        },
      },
    },
  },
};
