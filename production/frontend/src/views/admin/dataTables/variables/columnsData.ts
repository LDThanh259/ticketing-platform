export interface DevelopmentRow {
  name: string;
  technology: string;
  date: string;
  progress: number;
}

export interface CheckRow {
  name: string;
  checked: boolean;
  quantity: number;
  date: string;
  progress: number;
}

export interface ColumnsRow {
  name: string;
  progress: number;
  quantity: number;
  date: string;
}

export interface ComplexRow {
  name: string;
  status: 'Approved' | 'Disable' | 'Error';
  date: string;
  progress: number;
}

export const columnsDataDevelopment = [
  { Header: 'NAME', accessor: 'name' },
  { Header: 'TECH', accessor: 'technology' },
  { Header: 'DATE', accessor: 'date' },
  { Header: 'PROGRESS', accessor: 'progress' },
];

export const columnsDataCheck = [
  { Header: 'NAME', accessor: 'name' },
  { Header: 'PROGRESS', accessor: 'progress' },
  { Header: 'QUANTITY', accessor: 'quantity' },
  { Header: 'DATE', accessor: 'date' },
];

export const columnsDataColumns = [
  { Header: 'NAME', accessor: 'name' },
  { Header: 'PROGRESS', accessor: 'progress' },
  { Header: 'QUANTITY', accessor: 'quantity' },
  { Header: 'DATE', accessor: 'date' },
];

export const columnsDataComplex = [
  { Header: 'NAME', accessor: 'name' },
  { Header: 'STATUS', accessor: 'status' },
  { Header: 'DATE', accessor: 'date' },
  { Header: 'PROGRESS', accessor: 'progress' },
];

export const tableDataDevelopment: DevelopmentRow[] = [
  { name: 'Marketplace', technology: 'React', date: '12 Jan 2021', progress: 75.5 },
  { name: 'Horizon UI Free', technology: 'Vue.js', date: '21 Feb 2021', progress: 35.4 },
  { name: 'Weekly Updates', technology: 'Next.js', date: '13 Mar 2021', progress: 90 },
  { name: 'Venus 3D Asset', technology: 'React', date: '24 Jan 2021', progress: 50.5 },
];

export const tableDataCheck: CheckRow[] = [
  { name: 'Horizon UI PRO', checked: false, quantity: 2458, date: '12 Jan 2021', progress: 17.5 },
  { name: 'Horizon UI Free', checked: true, quantity: 1485, date: '21 Feb 2021', progress: 10.8 },
  { name: 'Weekly Update', checked: true, quantity: 1024, date: '13 Mar 2021', progress: 21.3 },
  { name: 'Marketplace', checked: false, quantity: 258, date: '24 Oct 2022', progress: 12.2 },
];

export const tableDataColumns: ColumnsRow[] = [
  { name: 'Horizon UI PRO', progress: 75.5, quantity: 2458, date: '12 Jan 2021' },
  { name: 'Horizon UI Free', progress: 25.5, quantity: 1485, date: '21 Feb 2021' },
  { name: 'Marketplace', progress: 90, quantity: 1024, date: '13 Mar 2021' },
  { name: 'Weekly Updates', progress: 50.5, quantity: 858, date: '24 Jan 2021' },
];

export const tableDataComplex: ComplexRow[] = [
  { name: 'Horizon UI PRO', status: 'Approved', date: '18 Apr 2022', progress: 75.5 },
  { name: 'Horizon UI Free', status: 'Disable', date: '18 Apr 2022', progress: 25.5 },
  { name: 'Marketplace', status: 'Error', date: '20 May 2021', progress: 90 },
  { name: 'Weekly Updates', status: 'Approved', date: '12 Jul 2021', progress: 50.5 },
];
