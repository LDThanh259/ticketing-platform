import avatar1 from '../../../../assets/img/avatars/avatar1.png';
import avatar2 from '../../../../assets/img/avatars/avatar2.png';
import avatar3 from '../../../../assets/img/avatars/avatar3.png';
import avatar4 from '../../../../assets/img/avatars/avatar4.png';

export interface TopCreatorRow {
  avatar: string;
  name: string;
  type: string;
  value: number;
}

export const columnsDataTopCreators = [
  { Header: 'NAME', accessor: 'name' },
  { Header: 'TYPE', accessor: 'type' },
  { Header: 'VALUE', accessor: 'value' },
];

export const tableDataTopCreators: TopCreatorRow[] = [
  { avatar: avatar1, name: 'Bessie Cooper', type: 'Bidding', value: 2300 },
  { avatar: avatar2, name: 'Guy Hawkins', type: 'Bidding', value: 1545 },
  { avatar: avatar3, name: 'Jane Cooper', type: 'Bidding', value: 1200 },
  { avatar: avatar4, name: 'Kristin Watson', type: 'Bidding', value: 990 },
];

export const historyItems = [
  { title: 'Sell order #28102', date: '12 JAN 9:10 PM' },
  { title: 'New NFT listed: Nft6', date: '11 JAN 8:40 PM' },
  { title: 'Payment received', date: '10 JAN 7:10 PM' },
  { title: 'Sell order #28101', date: '09 JAN 6:00 PM' },
];
