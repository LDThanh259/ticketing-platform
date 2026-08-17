interface CategoryFilterProps<T extends string> {
  items: readonly T[];
  active: T;
  onChange: (value: T) => void;
  label?: string;
}

/** Chip filter (tabs dạng chip) dùng cho danh mục sự kiện / thành phố. */
export function CategoryFilter<T extends string>({
  items,
  active,
  onChange,
  label,
}: CategoryFilterProps<T>) {
  return (
    <div className="tb-chips" role="group" aria-label={label ?? 'Bộ lọc'}>
      {items.map((item) => (
        <button
          key={item}
          type="button"
          className={`tb-chip${active === item ? ' tb-chip-active' : ''}`}
          onClick={() => onChange(item)}
          aria-pressed={active === item}
        >
          {item}
        </button>
      ))}
    </div>
  );
}
