import { Info, Landmark, Phone, User } from 'lucide-react';

export interface SettingsData {
  deliveryMode: 'E-Ticket' | 'Paper-Ticket';
  refundPolicy: 'No-Refund' | 'Refundable';
  supportContactName: string;
  supportContactPhone: string;
  seoKeywords: string;
}
export interface BankInfoData {
  bankName: string;
  accountNumber: string;
  accountHolder: string;
  bankBranch: string;
}

interface StepSettingsProps {
  data: SettingsData;
  onChange: (patch: Partial<SettingsData>) => void;
  bank: BankInfoData;
  onChangeBank: (patch: Partial<BankInfoData>) => void;
  readOnly?: boolean;
  /** Không có event.payout.update: hiện tài khoản (nếu được xem) nhưng không cho sửa. */
  bankReadOnly?: boolean;
  /** Thay lời nhắc mặc định khi khóa tài khoản vì lý do khác thiếu quyền. */
  bankNotice?: string;
}
const choices = [
  {
    key: 'deliveryMode',
    label: 'Hình thức nhận vé',
    options: [
      ['E-Ticket', 'Vé điện tử', 'Gửi mã QR qua email.'],
      ['Paper-Ticket', 'Vé giấy', 'Giao đến địa chỉ người mua.'],
    ],
  },
  {
    key: 'refundPolicy',
    label: 'Chính sách hoàn vé',
    options: [
      ['No-Refund', 'Không hoàn vé', 'Áp dụng sau khi thanh toán.'],
      ['Refundable', 'Cho phép hoàn vé', 'Theo điều kiện hoàn vé của sự kiện.'],
    ],
  },
] as const;

export default function StepSettings({
  data,
  onChange,
  bank,
  onChangeBank,
  readOnly,
  bankReadOnly,
  bankNotice,
}: StepSettingsProps) {
  return (
    <>
      <div className="ew-heading">
        <div>
          <h1>Cài đặt &amp; nhận tiền</h1>
          <p>Chọn cách giao vé, chính sách hoàn vé và thông tin hỗ trợ cho người mua.</p>
        </div>
      </div>
      <fieldset disabled={readOnly} className="ew-columns ew-settings">
        <legend className="sr-only">Cài đặt và nhận tiền</legend>
        <div>
          {choices.map(({ key, label, options }) => (
            <fieldset className="ew-choice-set" key={key}>
              <legend>{label}</legend>
              <div className="ew-pair">
                {options.map(([value, title, detail]) => (
                  <label key={value}>
                    <input
                      type="radio"
                      name={key}
                      value={value}
                      checked={data[key] === value}
                      onChange={() => onChange({ [key]: value })}
                    />
                    <span>
                      {title}
                      <small>{detail}</small>
                    </span>
                  </label>
                ))}
              </div>
            </fieldset>
          ))}
          <section className="ew-stack">
            <h2>Liên hệ hỗ trợ</h2>
            <p>Người mua có thể liên hệ khi gặp vấn đề về vé hoặc lịch diễn.</p>
            <div className="ew-pair">
              <label className="ew-field">
                Tên người liên hệ
                <span className="ew-input-icon">
                  <User size={17} />
                  <input
                    id="support-name"
                    name="supportContactName"
                    autoComplete="name"
                    value={data.supportContactName}
                    onChange={(e) => onChange({ supportContactName: e.target.value })}
                    placeholder="Nhập họ tên"
                  />
                </span>
              </label>
              <label className="ew-field">
                Điện thoại
                <span className="ew-input-icon">
                  <Phone size={17} />
                  <input
                    id="support-phone"
                    name="supportContactPhone"
                    type="tel"
                    autoComplete="tel"
                    value={data.supportContactPhone}
                    onChange={(e) => onChange({ supportContactPhone: e.target.value })}
                    placeholder="Nhập số điện thoại"
                  />
                </span>
              </label>
            </div>
            <p className="ew-hint">
              <Info size={16} />
              Có thể để trống khi lưu nháp.
            </p>
            <details>
              <summary>Từ khóa tìm kiếm</summary>
              <label className="ew-field">
                Từ khóa cho sự kiện
                <input
                  name="seoKeywords"
                  value={data.seoKeywords}
                  onChange={(e) => onChange({ seoKeywords: e.target.value })}
                  placeholder="Phân cách bằng dấu phẩy"
                />
              </label>
            </details>
          </section>
        </div>
        <fieldset
          disabled={bankReadOnly}
          className="ew-stack ew-bank"
          style={{ border: 0, margin: 0, padding: 0, minWidth: 0 }}
        >
          <h2>
            <Landmark size={21} /> Tài khoản nhận tiền
          </h2>
          <p>Dùng để đối soát và nhận doanh thu bán vé của ban tổ chức.</p>
          <label className="ew-field">
            Ngân hàng
            <input
              name="bankName"
              id="bk-name"
              list="ew-banks"
              placeholder="Nhập tên ngân hàng"
              value={bank.bankName}
              onChange={(e) => onChangeBank({ bankName: e.target.value })}
            />
            <datalist id="ew-banks">
              {[
                'ACB',
                'BIDV',
                'MB Bank',
                'Sacombank',
                'Techcombank',
                'Vietcombank',
                'VietinBank',
                'VPBank',
              ].map((name) => (
                <option key={name} value={name} />
              ))}
            </datalist>
          </label>
          <label className="ew-field">
            Chi nhánh
            <input
              name="bankBranch"
              id="bk-branch"
              placeholder="Nhập tên chi nhánh"
              value={bank.bankBranch}
              onChange={(e) => onChangeBank({ bankBranch: e.target.value })}
            />
          </label>
          <label className="ew-field">
            Số tài khoản
            <input
              name="accountNumber"
              id="bk-acc"
              inputMode="numeric"
              autoComplete="off"
              placeholder="Nhập số tài khoản"
              value={bank.accountNumber}
              onChange={(e) => onChangeBank({ accountNumber: e.target.value })}
            />
          </label>
          <label className="ew-field">
            Chủ tài khoản
            <input
              name="accountHolder"
              id="bk-holder"
              placeholder="Họ tên theo tài khoản ngân hàng"
              value={bank.accountHolder}
              onChange={(e) => onChangeBank({ accountHolder: e.target.value.toUpperCase() })}
            />
          </label>
          <p className="ew-hint">
            <Info size={16} />
            {bankReadOnly
              ? bankNotice ?? 'Bạn không có quyền sửa tài khoản nhận tiền của sự kiện này.'
              : 'Bạn có thể lưu nháp và bổ sung tài khoản sau.'}
          </p>
        </fieldset>
      </fieldset>
    </>
  );
}
