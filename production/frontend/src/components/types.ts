import type { ComponentType } from 'react';

export interface AppRoute {
  name: string;
  path: string;
  icon: string;
  component: ComponentType;
  permissionKey?: string;
  secondary?: boolean;
}
