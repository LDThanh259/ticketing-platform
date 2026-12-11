import { formatAmount, type SupportedCurrency } from '../../shared/money';

/** Missing, free and unavailable prices are communicated by the corner badge. */
export function EventPrice({ price, currency }: { price: number | null; currency?: SupportedCurrency }) {
  if (price === null || !Number.isFinite(price) || price <= 0) return null;
  return <p className="text-sm font-semibold tabular-nums text-accent">Từ {formatAmount(price, currency)}</p>;
}
