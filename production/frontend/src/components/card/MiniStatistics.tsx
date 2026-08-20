import type { ReactNode } from 'react';
import { StatCard } from '../ui/StatCard';

export interface MiniStatisticsProps {
  name: string;
  value: ReactNode;
  growth?: string;
  startContent?: ReactNode;
  endContent?: ReactNode;
}

/** Back-compat wrapper around the shared StatCard. */
export function MiniStatistics({
  name,
  value,
  growth,
  startContent,
  endContent,
}: MiniStatisticsProps) {
  return (
    <StatCard
      label={name}
      value={value}
      growth={growth}
      icon={startContent}
      footer={endContent}
    />
  );
}
