import { globalStyles } from './styles';
import { CardComponent } from './additions/card/card';
import { badgeStyles } from './components/badge';
import { buttonStyles } from './components/button';
import { inputStyles } from './components/input';
import { linkStyles } from './components/link';
import { progressStyles } from './components/progress';
import { sliderStyles } from './components/slider';
import { switchStyles } from './components/switch';
import { textareaStyles } from './components/textarea';
import { breakpoints } from './foundations/breakpoints';

export const theme = {
  breakpoints,
  ...globalStyles,
  ...badgeStyles,
  ...buttonStyles,
  ...linkStyles,
  ...progressStyles,
  ...sliderStyles,
  ...inputStyles,
  ...textareaStyles,
  ...switchStyles,
  ...CardComponent,
};

export type Theme = typeof theme;
