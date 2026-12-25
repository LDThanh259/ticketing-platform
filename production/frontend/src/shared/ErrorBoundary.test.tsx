import { useEffect, useState } from 'react';
import { MemoryRouter, Link, useLocation } from 'react-router-dom';
import { render, screen, fireEvent } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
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

  it('keeps the account shell mounted when switching account sections', () => {
    render(
      <MemoryRouter initialEntries={['/account/tickets']}>
        <RouteErrorBoundary><MountCounter /></RouteErrorBoundary>
        <Link to="/account/profile">profile</Link>
      </MemoryRouter>
    );
    expect(screen.getByTestId('mounts')).toHaveTextContent('1');
    fireEvent.click(screen.getByRole('link', { name: 'profile' }));
    expect(screen.getByTestId('mounts')).toHaveTextContent('1');
  });

  it('clears a crashed page when the pathname changes', () => {
    function Page() {
      const location = useLocation();
      if (location.pathname === '/account/broken') throw new Error('boom');
      return <span>healthy page</span>;
    }
    const error = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    render(
      <MemoryRouter initialEntries={['/account/broken']}>
        <RouteErrorBoundary><Page /></RouteErrorBoundary>
        <Link to="/account/fine">go fine</Link>
      </MemoryRouter>
    );
    expect(screen.getByText('Không thể hiển thị trang')).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'go fine' }));
    expect(screen.getByText('healthy page')).toBeTruthy();
    error.mockRestore();
  });
});