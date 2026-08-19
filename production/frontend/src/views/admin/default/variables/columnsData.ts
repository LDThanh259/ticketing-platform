export interface CheckRow {
  name: string;
  checked: boolean;
  quantity: number;
  date: string;
  progress: number;
}

export interface ComplexRow {
  name: string;
  status: 'Approved' | 'Disable' | 'Error';
  date: string;
  progress: number;
}

export const columnsDataCheck = [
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

export const tableDataCheck: CheckRow[] = [
  { name: 'Horizon UI PRO', checked: false, quantity: 2458, date: '12 Jan 2021', progress: 17.5 },
  { name: 'Horizon UI Free', checked: true, quantity: 1485, date: '21 Feb 2021', progress: 10.8 },
  { name: 'Weekly Update', checked: true, quantity: 1024, date: '13 Mar 2021', progress: 21.3 },
  { name: 'Venus 3D Asset', checked: true, quantity: 858, date: '24 Jan 2021', progress: 31.5 },
  { name: 'Marketplace', checked: false, quantity: 258, date: '24 Oct 2022', progress: 12.2 },
];

export const tableDataComplex: ComplexRow[] = [
  { name: 'Horizon UI PRO', status: 'Approved', date: '18 Apr 2022', progress: 75.5 },
  { name: 'Horizon UI Free', status: 'Disable', date: '18 Apr 2022', progress: 25.5 },
  { name: 'Marketplace', status: 'Error', date: '20 May 2021', progress: 90 },
  { name: 'Weekly Updates', status: 'Approved', date: '12 Jul 2021', progress: 50.5 },
];
