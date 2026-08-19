export const CardComponent = {
  components: {
    Card: {
      baseStyle: {
        p: '22px',
        display: 'flex',
        flexDirection: 'column',
        width: '100%',
        position: 'relative',
        boxShadow: '0px 5px 14px rgba(0, 0, 0, 0.05)',
        borderRadius: '20px',
      },
      variants: {
        elevated: {
          bg: 'white',
          boxShadow: '0px 18px 40px rgba(112, 144, 176, 0.12)',
        },
        glass: {
          bg: 'whiteAlpha.200',
          backdropFilter: 'blur(63px)',
          border: '1px solid',
          borderColor: 'whiteAlpha.100',
        },
      },
    },
  },
};
