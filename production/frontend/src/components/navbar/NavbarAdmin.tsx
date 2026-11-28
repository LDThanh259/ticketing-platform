import type { ReactNode } from 'react';
import { Menu, PanelLeft, Ticket } from 'lucide-react';

export interface NavbarAdminProps {
  brandText: string;
  onOpen?: () => void;
  rightContent?: ReactNode;
}

/**
 * Thanh trên cùng của admin theo thiết kế Ticketbox: tên khu vực trên desktop,
 * logo gọn trên mobile và các thao tác điều hướng ở bên phải.
 */
export function NavbarAdmin({ brandText, onOpen, rightContent }: NavbarAdminProps) {
  return (
    <header className="admin-header ui-navbar">
      <div className="ui-navbar-left">
        <button
          type="button"
          className="ui-navbar-burger"
          onClick={onOpen}
          aria-label="Mở menu điều hướng"
        >
          <PanelLeft className="t-ic ui-navbar-desktop-menu-icon" />
          <Menu className="t-ic ui-navbar-mobile-menu-icon" />
        </button>
        <h1 className="ui-navbar-title">{brandText}</h1>
        <span className="ui-navbar-mobile-brand" aria-label="Ticketbox">
          <Ticket aria-hidden="true" /> Ticketbox
        </span>
      </div>
      {rightContent}
    </header>
  );
}
