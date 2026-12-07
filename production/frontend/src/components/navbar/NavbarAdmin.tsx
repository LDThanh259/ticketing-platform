import type { ReactNode } from 'react';
import { PanelLeft, Search } from 'lucide-react';
import { SearchBar } from './searchBar/SearchBar';

export interface NavbarAdminProps {
  brandText: string;
  onOpen?: () => void;
  rightContent?: ReactNode;
  searchPlaceholder?: string;
  onSearch?: (value: string) => void;
  /** Nhãn phụ hiển thị cạnh tiêu đề (đường dẫn rút gọn). Chỉ để trình bày. */
  breadcrumb?: string;
  /** Nhãn phím tắt trong chip. Mặc định 'Ctrl K'. */
  searchHint?: string;
}

/**
 * Thanh trên cùng của admin.
 *
 * Ô tìm kiếm là một ô của lưới riêng: nó nằm trong cùng hàng với tiêu đề và
 * cụm tài khoản, và chip phím tắt nằm TRONG ô (cột thứ ba của chính nó).
 * Trước đây chip rơi xuống hàng 2 và tràn ra khỏi ô tìm kiếm vì ô được khai
 * báo `1fr auto` trong khi có ba phần tử con.
 */
export function NavbarAdmin({
  brandText,
  onOpen,
  rightContent,
  searchPlaceholder,
  onSearch,
  breadcrumb,
  searchHint = 'Ctrl K',
}: NavbarAdminProps) {
  return (
    <header className="admin-header ui-navbar">
      <div className="ui-navbar-left">
        <button
          type="button"
          className="ui-navbar-burger"
          onClick={onOpen}
          aria-label="Toggle sidebar"
        >
          <PanelLeft className="t-ic" />
        </button>
        <span className="ui-navbar-title">{brandText}</span>
        {breadcrumb ? <span className="t-crumb-s">{breadcrumb}</span> : null}
      </div>

      <div className="t-topbar-search">
        {onSearch ? (
          <SearchBar onSearch={onSearch} placeholder={searchPlaceholder} />
        ) : searchPlaceholder ? (
          <button
            type="button"
            className="t-search"
            aria-label={`Tìm kiếm — phím tắt ${searchHint}`}
          >
            <Search className="t-ic t-ic-s" aria-hidden="true" />
            <span>{searchPlaceholder}</span>
            <span className="t-kbd" aria-hidden="true">
              {searchHint}
            </span>
          </button>
        ) : null}
      </div>

      {rightContent}
    </header>
  );
}
