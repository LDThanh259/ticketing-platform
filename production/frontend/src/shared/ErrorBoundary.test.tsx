import { useEffect, useState } from 'react';
import { MemoryRouter, Link } from 'react-router-dom';
import { render, screen, fireEvent } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';
import { RouteErrorBoundary } from './ErrorBoundary';

/**
 * Bug thật: key theo `location.key` khiến mỗi lần đổi query (phân trang, bộ lọc)
 * tạo history entry mới → remount cả cây route → trang catalog mất danh sách đã tải.
 */
let mounts = 0;

function MountCounter() {
  const [, force] = useState(0);
  useEffect(() => {
    mounts += 1;
    force((value) => value + 1);
  }, []);
  return <span data-testid="mounts">{mounts}</span>;
}

function Harness() {
  return (
    <MemoryRouter initialEntries={['/catalog']}>
      <RouteErrorBoundary>
        <MountCounter />
      </RouteErrorBoundary>
      <Link to="/catalog?page=2">next page</Link>
      <Link to="/event/abc">other page</Link>
    </MemoryRouter>
  );
}

describe('RouteErrorBoundary', () => {
  beforeEach(() => {
    mounts = 0;
  });

  it('keeps the route tree mounted when only the query string changes', () => {
    render(<Harness />);

    expect(screen.getByTestId('mounts')).toHaveTextContent('1');
    fireEvent.click(screen.getByRole('link', { name: 'next page' }));
    expect(screen.getByTestId('mounts')).toHaveTextContent('1');
  });

  it('remounts when the pathname changes so a crashed page clears', () => {
    render(<Harness />);

    expect(screen.getByTestId('mounts')).toHaveTextContent('1');
    fireEvent.click(screen.getByRole('link', { name: 'other page' }));
    expect(screen.getByTestId('mounts')).toHaveTextContent('2');
  });
});