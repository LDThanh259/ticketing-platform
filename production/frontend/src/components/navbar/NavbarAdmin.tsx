import type { ReactNode } from 'react';
import { SearchBar } from './searchBar/SearchBar';

export interface NavbarAdminProps {
  brandText: string;
  onOpen?: () => void;
  rightContent?: ReactNode;
  searchPlaceholder?: string;
  onSearch?: (value: string) => void;
}

export function NavbarAdmin({
  brandText,
  onOpen,
  rightContent,
  searchPlaceholder,
  onSearch,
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
          ☰
        </button>
        <h1 className="ui-navbar-title">{brandText}</h1>
      </div>
      <div className="ui-navbar-right">
        {onSearch ? <SearchBar onSearch={onSearch} placeholder={searchPlaceholder} /> : null}
        {rightContent}
      </div>
    </header>
  );
}
