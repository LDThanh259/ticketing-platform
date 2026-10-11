import nft1 from '../assets/img/nfts/Nft1.png';
import nft2 from '../assets/img/nfts/Nft2.png';
import nft3 from '../assets/img/nfts/Nft3.png';
import nft4 from '../assets/img/nfts/Nft4.png';
import nft5 from '../assets/img/nfts/Nft5.png';
import nft6 from '../assets/img/nfts/Nft6.png';
import nftBanner from '../assets/img/nfts/NftBanner1.png';
import project1 from '../assets/img/profile/Project1.png';
import project2 from '../assets/img/profile/Project2.png';
import project3 from '../assets/img/profile/Project3.png';
import { EVENT_CATEGORIES } from '../shared/eventCategories';
import { formatTicketPrice, type SupportedCurrency } from '../shared/money';

export interface TicketingEvent {
  id: string;
  title: string;
  category: string;
  city: string;
  venue: string;
  dateLabel: string;
  dateDay: string;
  dateMonth: string;
  priceFrom: number; // 0 = miễn phí
  /** Tiền tệ của `priceFrom`; thiếu = VND, đúng như server ghi cho sự kiện cũ. */
  currency?: SupportedCurrency;
  image: string;
  featured?: boolean;
}

export const eventCategories = [
  'Tất cả',
  ...EVENT_CATEGORIES.map((category) => category.name),
] as const;

export const eventCities = ['Tất cả thành phố', 'TP. Hồ Chí Minh', 'Hà Nội', 'Đà Nẵng', 'Cần Thơ'];

/** Dữ liệu demo của dự án (nội dung & hình ảnh riêng của repo). */
export const events: TicketingEvent[] = [
  {
    id: 'ev-01',
    title: 'Đêm nhạc Acoustic Sài Gòn — Giai điệu mùa hè',
    category: 'live-music',
    city: 'TP. Hồ Chí Minh',
    venue: 'Nhà hát Bến Thành, Q.1',
    dateLabel: 'Thứ 7, 20:00 · 12/07',
    dateDay: '12',
    dateMonth: 'TH07',
    priceFrom: 350000,
    image: nft1,
    featured: true,
  },
  {
    id: 'ev-02',
    title: 'Lễ hội Ánh sáng Hà Nội 2026',
    category: 'festival-market',
    city: 'Hà Nội',
    venue: 'Quảng trường Ba Đình',
    dateLabel: 'Thứ 6 → CN · 18–20/07',
    dateDay: '18',
    dateMonth: 'TH07',
    priceFrom: 150000,
    image: nftBanner,
    featured: true,
  },
  {
    id: 'ev-03',
    title: 'Vở kịch "Gió Đông" — Sân khấu kịch Hà Nội',
    category: 'stage-art',
    city: 'Hà Nội',
    venue: 'Nhà hát Tuổi Trẻ',
    dateLabel: 'Chủ nhật, 15:00 · 20/07',
    dateDay: '20',
    dateMonth: 'TH07',
    priceFrom: 280000,
    image: project1,
    featured: true,
  },
  {
    id: 'ev-04',
    title: 'Marathon Biển Đà Nẵng 2026',
    category: 'sport',
    city: 'Đà Nẵng',
    venue: 'Công viên Biển Đông',
    dateLabel: 'Chủ nhật, 05:00 · 03/08',
    dateDay: '03',
    dateMonth: 'TH08',
    priceFrom: 500000,
    image: project2,
  },
  {
    id: 'ev-05',
    title: 'Triển lãm Nghệ thuật Đương đại Việt',
    category: 'exhibition',
    city: 'TP. Hồ Chí Minh',
    venue: 'Bảo tàng Mỹ thuật TP.HCM',
    dateLabel: 'Hàng ngày · 01–15/08',
    dateDay: '01',
    dateMonth: 'TH08',
    priceFrom: 120000,
    image: project3,
  },
  {
    id: 'ev-06',
    title: 'Festival Âm nhạc Điện tử EDM Waves',
    category: 'live-music',
    city: 'Đà Nẵng',
    venue: 'Bãi biển Mỹ Khê',
    dateLabel: 'Thứ 7, 18:00 · 09/08',
    dateDay: '09',
    dateMonth: 'TH08',
    priceFrom: 650000,
    image: nft2,
  },
  {
    id: 'ev-07',
    title: 'Rạp xiếc Gia đình: Chuyến phiêu lưu của Sóc',
    category: 'family-kids',
    city: 'TP. Hồ Chí Minh',
    venue: 'Nhà thi đấu Phú Thọ',
    dateLabel: 'Thứ 7 & CN · 12–13/07',
    dateDay: '12',
    dateMonth: 'TH07',
    priceFrom: 180000,
    image: nft3,
  },
  {
    id: 'ev-08',
    title: 'Hội chợ Ẩm thực Cuối tuần Hà Nội',
    category: 'food',
    city: 'Hà Nội',
    venue: 'Vườn hoa Lý Thái Tổ',
    dateLabel: 'Thứ 6 → CN · 25–27/07',
    dateDay: '25',
    dateMonth: 'TH07',
    priceFrom: 90000,
    image: nft4,
  },
  {
    id: 'ev-09',
    title: 'Show diễn Thời trang Thu Đông 2026',
    category: 'stage-art',
    city: 'Hà Nội',
    venue: 'Trung tâm Hội nghị Quốc gia',
    dateLabel: 'Thứ 6, 19:30 · 01/08',
    dateDay: '01',
    dateMonth: 'TH08',
    priceFrom: 400000,
    image: nft5,
  },
  {
    id: 'ev-10',
    title: 'Talk show Khởi nghiệp Công nghệ 2026',
    category: 'workshop',
    city: 'TP. Hồ Chí Minh',
    venue: 'Trung tâm Hội nghị White Palace',
    dateLabel: 'Thứ 5, 13:30 · 31/07',
    dateDay: '31',
    dateMonth: 'TH07',
    priceFrom: 0,
    image: nft6,
  },
];

export const featuredEvents = events.filter((event) => event.featured);

export function formatPrice(priceFrom: number, currency?: SupportedCurrency): string {
  if (priceFrom <= 0) {
    return 'Miễn phí';
  }
  return formatTicketPrice(priceFrom, currency);
}
