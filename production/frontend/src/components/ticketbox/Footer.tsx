interface FooterProps {
  onNavigate?: (route: string) => void;
}

/**
 * Site-wide footer (single instance at the root layout level).
 * Multi-column: brand + social, events, support, contact & policies.
 */
export function Footer({ onNavigate }: FooterProps) {
  const year = new Date().getFullYear();

  return (
    <footer className="tb-footer">
      <div className="tb-footer-inner">
        <div className="tb-footer-brand">
          <div className="tb-logo" style={{ cursor: 'default' }}>
            <span className="tb-logo-mark" aria-hidden="true">
              🎟️
            </span>
            <span className="tb-logo-name" style={{ color: '#fff' }}>
              Ticket<em>Hub</em>
            </span>
          </div>
          <p>
            Nền tảng bán vé sự kiện — âm nhạc, sân khấu, thể thao và hơn thế nữa.
            Mua vé nhanh chóng, an toàn và tiện lợi.
          </p>
          <div className="tb-footer-social">
            <a className="tb-social-btn" href="https://facebook.com" target="_blank" rel="noreferrer" aria-label="Facebook">
              f
            </a>
            <a className="tb-social-btn" href="https://youtube.com" target="_blank" rel="noreferrer" aria-label="YouTube">
              ▶
            </a>
            <a className="tb-social-btn" href="https://instagram.com" target="_blank" rel="noreferrer" aria-label="Instagram">
              ◎
            </a>
            <a className="tb-social-btn" href="https://tiktok.com" target="_blank" rel="noreferrer" aria-label="TikTok">
              ♪
            </a>
          </div>
        </div>

        <div>
          <h4>Sự kiện</h4>
          <ul>
            <li>
              <a href="#events" onClick={(e) => { e.preventDefault(); onNavigate?.('home'); }}>
                Sự kiện nổi bật
              </a>
            </li>
            <li>
              <a href="#categories" onClick={(e) => { e.preventDefault(); onNavigate?.('home'); }}>
                Danh mục sự kiện
              </a>
            </li>
            <li>
              <a href="#cities" onClick={(e) => { e.preventDefault(); onNavigate?.('home'); }}>
                Sự kiện theo thành phố
              </a>
            </li>
            <li>
              <a href="#organize" onClick={(e) => { e.preventDefault(); onNavigate?.('home'); }}>
                Tạo sự kiện của bạn
              </a>
            </li>
          </ul>
        </div>

        <div>
          <h4>Hỗ trợ</h4>
          <ul>
            <li><a href="#faq">Câu hỏi thường gặp</a></li>
            <li><a href="#guide">Hướng dẫn mua vé</a></li>
            <li><a href="#refund">Chính sách đổi trả & hoàn vé</a></li>
            <li><a href="#privacy">Chính sách bảo mật</a></li>
            <li><a href="#terms">Điều khoản sử dụng</a></li>
          </ul>
        </div>

        <div>
          <h4>Liên hệ</h4>
          <ul className="tb-footer-contact">
            <li>📍 123 Nguyễn Huệ, Quận 1, TP. Hồ Chí Minh</li>
            <li>📞 1900 1234 (8:00 – 22:00)</li>
            <li>✉️ hotro@tickethub.vn</li>
          </ul>
        </div>
      </div>

      <div className="tb-footer-bottom">
        <div className="tb-footer-bottom-inner">
          <span>© {year} TicketHub. Bảo lưu mọi quyền.</span>
          <span>Giao dịch an toàn · Thanh toán đa kênh</span>
        </div>
      </div>
    </footer>
  );
}
