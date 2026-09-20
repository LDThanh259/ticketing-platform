import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { uploadMediaFile, uploadMediaFilePresigned } from './catalogApi';

const asset = (overrides: Record<string, unknown> = {}) => ({
  id: 'media-1', ownerModule: 'Catalog', ownerEntityId: null, fileName: 'banner.png',
  contentType: 'image/png', sizeBytes: 12, kind: 0, status: 3, storageProvider: 'Local',
  createdAt: '2026-09-20T00:00:00Z', variants: [], ...overrides,
});

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status < 400, data }), {
    status, headers: { 'Content-Type': 'application/json' },
  });
}

describe('media upload contract', () => {
  beforeEach(() => {
    Object.defineProperty(document, 'cookie', { writable: true, value: 'XSRF-TOKEN=test' });
  });

  afterEach(() => vi.unstubAllGlobals());

  it('rejects an asset that is not Ready before checkpointing it', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json(asset({ status: 2 }))));
    await expect(uploadMediaFile(new File(['x'], 'banner.png', { type: 'image/png' })))
      .rejects.toThrow(/chưa ở trạng thái Ready/i);
  });

  it('revalidates ownership through the owner-scoped metadata endpoint', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(asset()))
      .mockResolvedValueOnce(json(asset({ ownerModule: 'Other' })));
    vi.stubGlobal('fetch', fetchMock);
    await expect(uploadMediaFile(new File(['x'], 'banner.png', { type: 'image/png' })))
      .rejects.toThrow(/không thuộc actor|không được phép/i);
  });

  it('reports an expired signed URL instead of hiding the upload failure', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json({ mediaId: 'media-1', uploadUrl: '/signed', expiresAt: '2020-01-01T00:00:00Z' }))
      .mockResolvedValueOnce(new Response('', { status: 403 }));
    vi.stubGlobal('fetch', fetchMock);
    await expect(uploadMediaFilePresigned(new File(['x'], 'large.png', { type: 'image/png' })))
      .rejects.toThrow(/Signed URL upload đã hết hạn/i);
  });
});
