import { Banner } from './components/Banner';
import { HistoryItem } from './components/HistoryItem';
import { TableTopCreators } from './components/TableTopCreators';

export default function NFTMarketplace() {
  return (
    <div className="view-page">
      <Banner />
      <div className="view-grid-2">
        <HistoryItem />
        <TableTopCreators />
      </div>
    </div>
  );
}
