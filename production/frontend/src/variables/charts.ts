import type { ChartOptions, ChartSeries } from '../components/charts/types';

// Daily Traffic — Dashboard Default
export const barChartDataDailyTraffic: ChartSeries[] = [
  { name: 'Daily Traffic', data: [20, 30, 40, 20, 45, 50, 30] },
];

export const barChartOptionsDailyTraffic: ChartOptions = {
  categories: ['00', '04', '08', '12', '14', '16', '18'],
  colors: ['var(--tbx-accent)'],
};

// User Activity
export const barChartDataUserActivity: ChartSeries[] = [
  { name: 'User Activity', data: [30, 45, 40, 55, 60, 70, 65, 80, 75, 90] },
];

export const barChartOptionsUserActivity: ChartOptions = {
  categories: ['M', 'T', 'W', 'T', 'F', 'S', 'S', 'M', 'T', 'W'],
  colors: ['var(--tbx-accent)'],
};

// Weekly Revenue
export const barChartDataWeeklyRevenue: ChartSeries[] = [
  { name: 'Weekly Revenue', data: [400, 370, 330, 390, 320, 350, 360] },
];

export const barChartOptionsWeeklyRevenue: ChartOptions = {
  categories: ['MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT', 'SUN'],
  colors: ['var(--tbx-accent)'],
};

// Pie chart — Storage
export const pieChartData = [63, 25, 12];

export const pieChartOptions = {
  labels: ['Your files', 'System', 'Empty'],
  colors: ['var(--tbx-accent)', 'var(--tbx-info)', 'var(--tbx-dim)'],
};

// Total Spent — Line chart
export const lineChartDataTotalSpent: ChartSeries[] = [
  { name: 'Revenue', data: [50, 64, 48, 66, 49, 68] },
  { name: 'Profit', data: [30, 40, 24, 46, 20, 46] },
];

export const lineChartOptionsTotalSpent: ChartOptions = {
  categories: ['SEP', 'OCT', 'NOV', 'DEC', 'JAN', 'FEB'],
  colors: ['var(--tbx-accent)', 'var(--tbx-info)'],
};
