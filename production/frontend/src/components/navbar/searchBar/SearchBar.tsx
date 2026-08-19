import type { InputHTMLAttributes } from 'react';

export interface SearchBarProps extends Omit<InputHTMLAttributes<HTMLInputElement>, 'onChange'> {
  onSearch?: (value: string) => void;
}

export function SearchBar({ onSearch, placeholder = 'Search...', ...rest }: SearchBarProps) {
  return (
    <div className="ui-search">
      <span className="ui-search-icon" aria-hidden="true">
        🔍
      </span>
      <input
        type="search"
        placeholder={placeholder}
        onChange={(event) => onSearch?.(event.target.value)}
        {...rest}
      />
    </div>
  );
}
