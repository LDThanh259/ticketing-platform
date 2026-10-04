import { Banner } from './components/Banner';
import { HistoryItem } from './components/HistoryItem';
import { TableTopCreators } from './components/TableTopCreators';

export default function NFTMarketplace() {
  return (
    <section className="t-stack view-page" aria-labelledby="marketplace-title">
      <div className="page-header">
        <div>
          <h2 id="marketplace-title" className="page-title">
            Chợ NFT
          </h2>
          <p className="page-subtitle">Trang mẫu marketplace trong admin.</p>
        </div>
      </div>
      <Banner />
      <div className="view-grid-2">
        <HistoryItem />
        <TableTopCreators />
      </div>
    </section>
  );
}
