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

  it('keeps a 404/expired asset failure visible', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 404 })));
    function Probe() {
      const resource = useScopedMediaResource('missing-asset');
      return <span>{resource.status}:{resource.error}</span>;
    }
    render(<>
      <ScopedMediaImage mediaId="missing-asset" alt="Banner" />
      <Probe />
    </>);
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent(/404/));
    expect(screen.getByText(/error:.*404/)).toBeInTheDocument();
  });

  it('recognizes internal media download URLs', () => {
    expect(mediaIdFromDownloadUrl('https://api.example/api/media/media-1/download')).toBe('media-1');
    expect(mediaIdFromDownloadUrl('https://cdn.example/map.png')).toBeUndefined();
    expect(mediaIdFromDownloadUrl(42 as unknown as string)).toBeUndefined();
    expect(mediaIdFromDownloadUrl('/api/media/%E0%A4%A/download')).toBeUndefined();
  });
});
