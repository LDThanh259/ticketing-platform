import { Link } from 'react-router-dom';

export function TermsPage() {
  return (
    <main className="page">
      <article className="mx-auto max-w-3xl space-y-6 rounded-2xl border border-border bg-surface p-5 sm:p-8">
        <header className="space-y-2">
          <p className="text-sm font-semibold text-accent">Ticketbox · Dành cho người mua vé</p>
          <h1 className="text-2xl font-bold text-ink">Điều khoản mua vé</h1>
          <p className="text-base leading-relaxed text-muted">
            Vui lòng đọc các thông tin dưới đây trước khi xác nhận đơn hàng. Quy định riêng của từng sự kiện được hiển thị trên trang sự kiện và cũng áp dụng cho vé của sự kiện đó.
          </p>
        </header>

        <section className="space-y-2">
          <h2 className="text-lg font-semibold text-ink">Giữ vé và thời hạn</h2>
          <p className="text-base leading-relaxed text-muted">
            Thời gian giữ vé bắt đầu khi bạn xác nhận lựa chọn để tiếp tục thanh toán. Hãy hoàn tất trước thời hạn hiển thị tại bước thanh toán. Khi hết hạn, vé được mở bán lại và bạn cần chọn vé mới.
          </p>
        </section>

        <section className="space-y-2">
          <h2 className="text-lg font-semibold text-ink">Giá vé và thanh toán</h2>
          <p className="text-base leading-relaxed text-muted">
            Hãy kiểm tra số lượng vé và tổng thanh toán trước khi tiếp tục. Nếu giá hoặc phí thay đổi, bạn sẽ được xem và xác nhận lại tổng tiền trước khi tạo đơn. Vé chỉ được phát hành sau khi khoản thanh toán được xác nhận.
          </p>
        </section>

        <section className="space-y-2">
          <h2 className="text-lg font-semibold text-ink">Thông tin người mua và vé điện tử</h2>
          <p className="text-sm leading-relaxed text-muted">
            Hãy nhập chính xác họ tên, email và số điện thoại. Vé điện tử được gửi tới email bạn cung cấp; vui lòng kiểm tra cả hộp thư rác. Giữ mã vé hoặc mã QR riêng tư và xuất trình vé theo hướng dẫn của ban tổ chức khi tham dự.
          </p>
        </section>

        <section className="space-y-2">
          <h2 className="text-lg font-semibold text-ink">Đổi, hủy và hoàn tiền</h2>
          <p className="text-base leading-relaxed text-muted">
            Việc đổi hoặc hoàn vé, cũng như cách xử lý khi sự kiện thay đổi hoặc bị hủy, phụ thuộc vào quy định riêng của sự kiện. Hãy xem trang sự kiện hoặc liên hệ ban tổ chức để được hướng dẫn.
          </p>
        </section>

        <section className="space-y-2">
          <h2 className="text-lg font-semibold text-ink">Xác nhận điều khoản</h2>
          <p className="text-base leading-relaxed text-muted">
            Khi đánh dấu đồng ý tại bước checkout, bạn xác nhận đã đọc các điều khoản này cùng những quy định riêng được nêu trên trang sự kiện.
          </p>
        </section>

        <Link to="/catalog" className="inline-flex min-h-11 items-center rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent">
          Quay lại danh sách sự kiện
        </Link>
      </article>
    </main>
  );
}
