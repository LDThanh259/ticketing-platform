interface SearchBarProps {
  value?: string;
  placeholder?: string;
  onChange?: (value: string) => void;
  onSearch?: (value: string) => void;
  id?: string;
}

/**
 * Pill-style search input used by the ticketbox-style header and the home
 * page. Plain controlled input — no external UI framework.
 */
export function SearchBar({
  value,
  placeholder = 'Tìm kiếm sự kiện, nghệ sĩ, địa điểm...',
  onChange,
  onSearch,
  id,
}: SearchBarProps) {
  return (
    <div className="tb-search">
      <span className="tb-search-icon" aria-hidden="true">
        🔍
      </span>
      <input
        id={id}
        type="search"
        inputMode="search"
        placeholder={placeholder}
        value={value ?? ''}
        onChange={(event) => onChange?.(event.target.value)}
        onKeyDown={(event) => {
          if (event.key === 'Enter') {
            onSearch?.(event.currentTarget.value);
          }
        }}
        aria-label={placeholder}
      />
    </div>
  );
}
