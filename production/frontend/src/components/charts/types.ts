export interface ChartSeries {
  name: string;
  data: number[];
}

export interface ChartOptions {
  categories?: string[];
  colors?: string[];
  height?: number | string;
  stacked?: boolean;
}
