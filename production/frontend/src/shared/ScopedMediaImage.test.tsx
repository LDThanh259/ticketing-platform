import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import ScopedMediaImage, { mediaIdFromDownloadUrl } from './ScopedMediaImage';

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

  it('recognizes internal media download URLs', () => {
    expect(mediaIdFromDownloadUrl('https://api.example/api/media/media-1/download')).toBe('media-1');
    expect(mediaIdFromDownloadUrl('https://cdn.example/map.png')).toBeUndefined();
  });
});
