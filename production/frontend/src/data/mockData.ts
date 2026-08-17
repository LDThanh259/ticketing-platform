import type {
  Destination,
  Event,
  HeroBanner,
  NavItem,
  PromoBannerData,
  SpecialEvent,
  Star,
} from '../types'

const img = (seed: string, w: number, h: number) =>
  `https://picsum.photos/seed/${seed}/${w}/${h}`

/* ---------------- Hero banners ---------------- */
export const heroBanners: HeroBanner[] = [
  {
    id: 'hero-1',
    image: img('sayhi-playhits', 900, 520),
    title: 'SAY HI Playhits',
    date: '13.09.2026',
    location: 'Vạn Phúc City, TPHCM',
  },
  {
    id: 'hero-2',
    image: img('dem-di-cham', 900, 520),
    title: 'Đêm Đi Chăm Sân Cang Xúc',
    date: '05.09.2026',
    location: 'Nhà hát Bến Thành, TPHCM',
  },
]

/* ---------------- Featured stars ---------------- */
export const featuredStars: Star[] = [
  { id: 'star-1', name: 'Vie Concert', image: img('vie-concert', 160, 160), verified: true },
  { id: 'star-2', name: 'SS Label', image: img('ss-label', 160, 160), verified: true },
  { id: 'star-3', name: 'Phùng Khánh Linh', image: img('phung-khanh-linh', 160, 160), verified: true },
  { id: 'star-4', name: 'Jun Phạm', image: img('jun-pham', 160, 160), verified: true },
  { id: 'star-5', name: 'Cheng', image: img('cheng', 160, 160), verified: true },
  { id: 'star-6', name: 'Subicha', image: img('subicha', 160, 160), verified: true },
  { id: 'star-7', name: 'Hoàng Dũng', image: img('hoang-dung', 160, 160), verified: true },
]

/* ---------------- Special events (vertical posters) ---------------- */
export const specialEvents: SpecialEvent[] = [
  {
    id: 'special-1',
    title: 'GenZone BINGO!',
    image: img('genzone-bingo', 420, 560),
    date: '26.09 - 04.10.2026',
  },
  {
    id: 'special-2',
    title: 'Việt Nam Hoàng Sống',
    image: img('vietnam-hoang-song', 420, 560),
    date: '20.09.2026',
  },
  {
    id: 'special-3',
    title: 'Blue Hour',
    image: img('blue-hour', 420, 560),
    date: '12.09.2026',
  },
  {
    id: 'special-4',
    title: 'Concert Journey x Passion',
    image: img('journey-passion', 420, 560),
    date: '18.09.2026',
  },
  {
    id: 'special-5',
    title: '',
    image: '',
    date: '26/09 - 04.10.2026',
    isCountdown: true,
  },
]

/* ---------------- Trending events (ranked 1-4) ---------------- */
export const trendingEvents: Event[] = [
  {
    id: 'trend-1',
    title: 'SAO Bang Concert',
    image: img('sao-bang-concert', 420, 300),
    price: 550000,
    date: '22.09.2026',
    rank: 1,
    badge: 'Mở bán',
  },
  {
    id: 'trend-2',
    title: 'Vươn Mình Đi Chỗi',
    image: img('vuon-minh-di-choi', 420, 300),
    price: 350000,
    date: '26.09.2026',
    rank: 2,
  },
  {
    id: 'trend-3',
    title: 'Bún Chưng Vũ Kịch Việt Nam',
    image: img('bun-chung-vu-kich', 420, 300),
    price: 400000,
    date: '19.09.2026',
    rank: 3,
  },
  {
    id: 'trend-4',
    title: 'Hòa Nhạc Giao Hưởng Ánh Trăng',
    image: img('hoa-nhac-anh-trang', 420, 300),
    price: 280000,
    date: '22.09.2026',
    rank: 4,
  },
]

/* ---------------- Weekend / Month events ---------------- */
export const weekendEvents: Event[] = [
  {
    id: 'weekend-1',
    title: '[VIVIAN VU\'S CANDLES] Workshop Làm Nến Thơm',
    image: img('vivian-candles', 420, 300),
    price: 990000,
    date: '21.09.2026',
    badge: 'Workshop',
  },
  {
    id: 'weekend-2',
    title: '[Để Garden] Kokedama Workshop',
    image: img('de-garden-kokedama', 420, 300),
    price: 690000,
    date: '21.09.2026',
    badge: 'Workshop',
  },
  {
    id: 'weekend-3',
    title: 'Loaloa Show: Khi Di Sản Hóa Vũ Điệu',
    image: img('loaloa-show', 420, 300),
    price: 450000,
    date: '21.09.2026',
    badge: 'Sân khấu',
  },
  {
    id: 'weekend-4',
    title: 'VBA 2026 - Saigon Heat vs Home Game Wings 21.08',
    image: img('vba-saigon-heat', 420, 300),
    price: 150000,
    date: '21.08.2026',
    badge: 'Thể thao',
  },
]

export const monthEvents: Event[] = [
  {
    id: 'month-1',
    title: 'Infinity Racing - Trải Nghiệm Đường Đua Go-Kart',
    image: img('infinity-racing', 420, 300),
    price: 250000,
    date: '15.09.2026',
    badge: 'Trải nghiệm',
  },
  {
    id: 'month-2',
    title: 'MOOD Show: Tối Thanh Thô - Hồ Đông Quân',
    image: img('mood-show', 420, 300),
    price: 600000,
    date: '17.09.2026',
    badge: 'Nhạc sống',
  },
  {
    id: 'month-3',
    title: 'VinWonders Nha Trang - Vé Combo Vui Chơi',
    image: img('vinwonders-nhatrang', 420, 300),
    price: 890000,
    date: '30.09.2026',
    badge: 'Tham quan',
  },
  {
    id: 'month-4',
    title: 'Chào Show - The Sound of Vietnam',
    image: img('chao-show', 420, 300),
    price: 500000,
    date: '28.09.2026',
    badge: 'Sân khấu',
  },
]

/* ---------------- Resale tickets ---------------- */
export const resaleEvents: Event[] = [
  {
    id: 'resale-1',
    title: 'Xoay Tròn Concert - Hoàng Dũng',
    image: img('xoay-tron-concert', 420, 300),
    price: 800000,
    date: '06.09.2026',
  },
  {
    id: 'resale-2',
    title: 'Nhà Hát Kịch IDECAF: Tấm Cám Đại Chiến',
    image: img('tam-cam-dai-chien', 420, 300),
    price: 600000,
    date: '28.08.2026',
  },
]

/* ---------------- Nhạc sống ---------------- */
export const musicEvents: Event[] = [
  {
    id: 'music-1',
    title: '[HBSO] Vũ Kịch Hồ Thiên Nga Ballet Swan Lake',
    image: img('swan-lake', 420, 300),
    price: 800000,
    date: '12.09.2026',
  },
  {
    id: 'music-2',
    title: '2026 WHIB Fan Concert in Ho Chi Minh',
    image: img('whib-fan-concert', 420, 300),
    price: 1200000,
    date: '19.09.2026',
  },
  {
    id: 'music-3',
    title: 'MOOD Show: Tối Thanh Thô - Hồ Đông Quân',
    image: img('mood-ho-dong-quan', 420, 300),
    price: 650000,
    date: '17.09.2026',
  },
  {
    id: 'music-4',
    title: '[Cat&Mouse] Quốc Thiên + Thu Hằng',
    image: img('cat-mouse-quoc-thien', 420, 300),
    price: 750000,
    date: '25.09.2026',
  },
]

/* ---------------- Sân khấu & Nghệ thuật ---------------- */
export const artEvents: Event[] = [
  {
    id: 'art-1',
    title: 'Art Workshop Uji Matcha Cheesecake Tarte',
    image: img('uji-matcha-tarte', 420, 300),
    price: 850000,
    date: '20.09.2026',
  },
  {
    id: 'art-2',
    title: 'Chào Show - The Sound of Vietnam',
    image: img('sound-of-vietnam', 420, 300),
    price: 500000,
    date: '28.09.2026',
  },
  {
    id: 'art-3',
    title: 'Special Collection Giant NYC Chunky Cookies',
    image: img('nyc-chunky-cookies', 420, 300),
    price: 750000,
    date: '27.09.2026',
  },
  {
    id: 'art-4',
    title: 'SKNT Trường Hùng Minh: Hẹn Em Rằm Tháng 7',
    image: img('hen-em-ram-thang-7', 420, 300),
    price: 350000,
    date: '13.09.2026',
  },
]

/* ---------------- Hội thảo & Workshop ---------------- */
export const workshopEvents: Event[] = [
  {
    id: 'ws-1',
    title: '[Flower 1989\'s] Workshop Solid Perfume',
    image: img('solid-perfume', 420, 300),
    price: 690000,
    date: '22.09.2026',
  },
  {
    id: 'ws-2',
    title: '[Garden Art] Workshop Terrarium Cake',
    image: img('terrarium-cake', 420, 300),
    price: 720000,
    date: '23.09.2026',
  },
  {
    id: 'ws-3',
    title: '[Garden Art] Workshop Carrot Cake',
    image: img('carrot-cake', 420, 300),
    price: 720000,
    date: '24.09.2026',
  },
  {
    id: 'ws-4',
    title: 'Vivian Vu\'s Candles - Workshop Làm Sáp Thơm',
    image: img('sap-thom', 420, 300),
    price: 950000,
    date: '26.09.2026',
  },
]

/* ---------------- Tham quan & Trải nghiệm ---------------- */
export const travelEvents: Event[] = [
  {
    id: 'travel-1',
    title: 'Khu Vui Chơi Nhà Chen - Ước Mơ Xanh',
    image: img('nha-chen-uoc-mo-xanh', 420, 300),
    price: 199000,
    date: '01.10.2026',
  },
  {
    id: 'travel-2',
    title: 'Vinpearl Safari Phú Quốc',
    image: img('vinpearl-safari', 420, 300),
    price: 950000,
    date: 'Hằng ngày',
  },
  {
    id: 'travel-3',
    title: 'VinWonders Nam Hội An',
    image: img('vinwonders-hoian', 420, 300),
    price: 850000,
    date: 'Hằng ngày',
  },
  {
    id: 'travel-4',
    title: 'VinWonders Nha Trang',
    image: img('vinwonders-nhatrang-2', 420, 300),
    price: 890000,
    date: 'Hằng ngày',
  },
]

/* ---------------- Thể thao & Thể loại khác ---------------- */
export const sportEvents: Event[] = [
  {
    id: 'sport-1',
    title: 'Infinity Racing - Trải Nghiệm Đường Đua Go-Kart',
    image: img('go-kart', 420, 300),
    price: 250000,
    date: '15.09.2026',
  },
  {
    id: 'sport-2',
    title: '[Flower 1989\'s] Mid Autumn Glass Paper Lantern',
    image: img('glass-paper-lantern', 420, 300),
    price: 550000,
    date: '25.09.2026',
  },
  {
    id: 'sport-3',
    title: 'VBA 2026 - Saigon Heat Home Game Wings 23.08',
    image: img('vba-heat-wings-2', 420, 300),
    price: 150000,
    date: '23.08.2026',
  },
  {
    id: 'sport-4',
    title: 'Junior Mark: New Horizon in Vietnam',
    image: img('junior-mark', 420, 300),
    price: 400000,
    date: '30.09.2026',
  },
]

/* ---------------- Destinations ---------------- */
export const destinations: Destination[] = [
  { id: 'dest-1', name: 'Tp. Hồ Chí Minh', image: img('tp-ho-chi-minh', 600, 400) },
  { id: 'dest-2', name: 'Hà Nội', image: img('ha-noi', 600, 400) },
  { id: 'dest-3', name: 'Đà Lạt', image: img('da-lat', 600, 400) },
  { id: 'dest-4', name: 'Vị trí khác', image: img('vi-tri-khac', 600, 400) },
]

/* ---------------- Promo banners ---------------- */
export const promoBanners: PromoBannerData[] = [
  {
    id: 'promo-grab',
    bgClass: 'bg-gradient-to-r from-[#0b3d2c] via-[#0f5c3d] to-[#178a52]',
    chip: 'GrabBike · GrabCar · ticketbox',
    title: 'Giảm 20% Tối đa đến 100K',
    subtitle: 'Lên đồ đi event, lên xe đi cùng Grab',
    ctaText: 'Đặt xe ngay',
    image: img('grab-rider', 460, 320),
    imageAlt: 'Grab',
  },
  {
    id: 'promo-hdbank',
    bgClass: 'bg-gradient-to-r from-[#f7b500] via-[#ff9d00] to-[#ff7a00]',
    chip: 'HDBank x ticketbox',
    title: 'Quẹt Thẻ HDBank',
    subtitle: 'Giảm 50.000đ / Giảm 500.000đ',
    ctaText: 'Khám phá ưu đãi',
    image: img('hdbank-card', 460, 320),
    imageAlt: 'HDBank',
  },
  {
    id: 'promo-vib',
    bgClass: 'bg-gradient-to-r from-[#0b1f4b] via-[#14357f] to-[#1e4fb8]',
    chip: 'VIB',
    title: 'Mở Thẻ Mới Nhận Liền Ưu Đãi 500K',
    subtitle: 'Mở thẻ VIB - Nhận ưu đãi liền tay',
    ctaText: 'Mở thẻ ngay',
    image: img('vib-card', 460, 320),
    imageAlt: 'VIB',
  },
]

/* ---------------- Nav ---------------- */
export const navItems: NavItem[] = [
  { id: 'nav-1', label: 'Nhạc sống', href: '#music', hasDropdown: true },
  { id: 'nav-2', label: 'Sân khấu & Nghệ thuật', href: '#art', hasDropdown: true },
  { id: 'nav-3', label: 'Thể Thao', href: '#sport', hasDropdown: true },
  { id: 'nav-4', label: 'Hội thảo & Workshop', href: '#workshop', hasDropdown: true },
  { id: 'nav-5', label: 'Tham quan & Trải nghiệm', href: '#travel', hasDropdown: true },
  { id: 'nav-6', label: 'Khác', href: '#', hasDropdown: true },
  { id: 'nav-7', label: 'Vé bán lại', href: '#resale' },
  { id: 'nav-8', label: 'Blog', href: '#' },
]
