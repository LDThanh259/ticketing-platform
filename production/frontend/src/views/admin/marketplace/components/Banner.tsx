import banner from '../../../../assets/img/nfts/NftBanner1.png';
import { Card } from '../../../../components/card/Card';

export function Banner() {
  return (
    <Card className="marketplace-banner">
      <div className="marketplace-banner-inner">
        <span className="mini-stat-label">NFT Marketplace</span>
        <h2>Discover, collect & sell extraordinary NFTs</h2>
        <p>Explore the top NFT collections and manage your digital assets.</p>
        <button type="button" className="btn btn-primary">
          Explore Now
        </button>
      </div>
      <img src={banner} alt="NFT banner" />
    </Card>
  );
}
