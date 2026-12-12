import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import ScopedMediaImage, { mediaIdFromDownloadUrl, useScopedMediaResource } from './ScopedMediaImage';

describe('ScopedMediaImage', () => {
  beforeEach(() => {
    localStorage.setItem('ticketing.currentOrganizationId', 'org-1');
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      value: vi.fn(() => 'blob:scoped-media'),
    });
    Object.defineProperty(URL, 'revokeObjectURL', {
      configurable: true,
      value: vi.fn(),
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.removeItem('ticketing.currentOrganizationId');
  });

  it('resolves a private asset with the organization header', async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(new Blob(['image'], { type: 'image/png' }), { status: 200 }),
    );
    vi.stubGlobal('fetch', fetchMock);

    render(<ScopedMediaImage mediaId="media-1" alt="Banner" />);

    await waitFor(() => expect(screen.getByAltText('Banner')).toHaveAttribute('src', 'blob:scoped-media'));
    expect(new Headers(fetchMock.mock.calls[0]?.[1]?.headers).get('X-Organization-Id')).toBe('org-1');
  });

  it('loads a public map image without a selected organization', async () => {
    localStorage.removeItem('ticketing.currentOrganizationId');
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(new Blob(['court'], { type: 'image/png' }), { status: 200 }),
    );
    vi.stubGlobal('fetch', fetchMock);

    render(<ScopedMediaImage mediaId="public-court" alt="Sân bóng rổ" />);

    await waitFor(() => expect(screen.getByAltText('Sân bóng rổ')).toHaveAttribute('src', 'blob:scoped-media'));
    expect(fetchMock.mock.calls[0]?.[0]).toMatch(/\/api\/media\/public-court\/download$/);
    expect(new Headers(fetchMock.mock.calls[0]?.[1]?.headers).has('X-Organization-Id')).toBe(false);
  });

  it('reports denied private media for guests instead of leaving it loading', async () => {
    localStorage.removeItem('ticketing.currentOrganizationId');
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 403 })));

    render(<ScopedMediaImage mediaId="private-court" alt="Sân riêng" />);

    const placeholder = await screen.findByRole('img', { name: /Sân riêng: không tải được ảnh/ });
    expect(placeholder).toHaveAttribute('title', expect.stringContaining('organization'));
    expect(screen.queryByAltText('Sân riêng')).not.toBeInTheDocument();
  });

  it('giữ khung ảnh ổn định và nói rõ khi tải lỗi, không lộ lỗi kỹ thuật', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 404 })));
    function Probe() {
      const resource = useScopedMediaResource('missing-asset');
      return <span>{resource.status}:{resource.error}</span>;
    }
    render(<>
      <ScopedMediaImage mediaId="missing-asset" alt="Banner" className="h-full w-full" />
      <Probe />
    </>);
    // Khung giữ nguyên: nội dung lỗi nằm TRONG khung (do className của caller đặt
    // chiều cao), không phải một <span> thay cả khung làm sụp layout.
    const placeholder = await screen.findByRole('img', { name: /Banner: không tải được ảnh/ });
    expect(placeholder).toHaveAttribute('title', expect.stringContaining('404'));
    expect(screen.getByText(/error:.*404/)).toBeInTheDocument();
  });

  it('lỗi mạng không được lộ nguyên văn thông báo của trình duyệt', async () => {
    // fetch() ném TypeError("Failed to fetch") khi mất mạng — không phải lỗi do ta soạn.
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    function Probe() {
      const resource = useScopedMediaResource('flaky-asset');
      return <span data-testid="error">{resource.error}</span>;
    }
    render(<Probe />);

    await waitFor(() => expect(screen.getByTestId('error')).not.toHaveTextContent(''));
    expect(screen.getByTestId('error').textContent).not.toMatch(/failed to fetch|networkerror/i);
    expect(screen.getByTestId('error')).toHaveTextContent(/Không tải được ảnh/);
  });

  it('recognizes internal media download URLs', () => {
    expect(mediaIdFromDownloadUrl('https://api.example/api/media/media-1/download')).toBe('media-1');
    expect(mediaIdFromDownloadUrl('https://cdn.example/map.png')).toBeUndefined();
    expect(mediaIdFromDownloadUrl(42 as unknown as string)).toBeUndefined();
    expect(mediaIdFromDownloadUrl('/api/media/%E0%A4%A/download')).toBeUndefined();
  });
});
