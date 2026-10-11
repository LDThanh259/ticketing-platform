import { afterEach, describe, expect, it, vi } from 'vitest';
import { verifyOfflineQr, type OfflineCheckInBundle } from './offlineScanner';

const SHOW = '11111111-1111-4111-8111-111111111111';
const TICKET = '33333333-3333-4333-8333-333333333333';
const KEY = {
  kid: 'key-1', algorithm: 'ES256', publicKeySpkiBase64: 'AQ==',
  notBefore: '2026-01-01T00:00:00Z', notAfter: null, acceptsVerification: true,
};
const bundle: OfflineCheckInBundle = {
  bundleId: 'bundle-1', staffUserId: 'staff-1', showId: SHOW, gateId: 'gate-1',
  assignmentValidFrom: '2026-10-01T00:00:00Z',
  issuedAt: '2026-10-01T00:00:00Z', expiresAt: '2026-10-03T00:00:00Z',
  issuer: 'ticketbox', audience: 'admission', publicKeys: [KEY],
  tickets: [{ ticketId: TICKET, tokenVersion: 1, seatLabel: 'A-1', sectionId: 'section-1' }],
};

const segment = (value: unknown) => btoa(JSON.stringify(value))
  .replace(/=/g, '').replace(/\+/g, '-').replace(/\//g, '_');
const token = (tokenVersion = 1) => [
  segment({ alg: 'ES256', kid: 'key-1' }),
  segment({ ticketId: TICKET, showId: SHOW, tokenVersion, kid: 'key-1', iss: 'ticketbox', aud: 'admission', iat: 1790812800, exp: 1790899200 }),
  'c2lnbmF0dXJl',
].join('.');

afterEach(() => vi.unstubAllGlobals());

describe('verifyOfflineQr', () => {
  it('verifies the local QR signature and requires a matching issued-ticket snapshot', async () => {
    const subtle = {
      importKey: vi.fn().mockResolvedValue({} as CryptoKey),
      verify: vi.fn().mockResolvedValue(true),
    };
    vi.stubGlobal('crypto', { subtle });

    const result = await verifyOfflineQr(token(), bundle, new Date('2026-10-01T12:00:00Z'));
    expect(result).toEqual({ valid: true, ticket: bundle.tickets[0] });
    expect(subtle.verify).toHaveBeenCalledOnce();
  });

  it('rejects a bad signature and a ticket version outside the snapshot', async () => {
    const subtle = {
      importKey: vi.fn().mockResolvedValue({} as CryptoKey),
      verify: vi.fn().mockResolvedValue(false),
    };
    vi.stubGlobal('crypto', { subtle });
    expect(await verifyOfflineQr(token(), bundle, new Date('2026-10-01T12:00:00Z')))
      .toEqual({ valid: false, code: 'INVALID_TOKEN' });

    subtle.verify.mockResolvedValue(true);
    expect(await verifyOfflineQr(token(2), bundle, new Date('2026-10-01T12:00:00Z')))
      .toEqual({ valid: false, code: 'TICKET_NOT_IN_OFFLINE_SNAPSHOT' });
  });

  it('does not use the untrusted device clock to verify the QR', async () => {
    const subtle = {
      importKey: vi.fn().mockResolvedValue({} as CryptoKey),
      verify: vi.fn().mockResolvedValue(true),
    };
    vi.stubGlobal('crypto', { subtle });
    const result = await verifyOfflineQr(token(), bundle, new Date('2026-10-04T00:00:00Z'));
    expect(result).toEqual({ valid: true, ticket: bundle.tickets[0] });
  });

  it('blocks a ticket after the server reports a version change or revocation', async () => {
    const subtle = {
      importKey: vi.fn().mockResolvedValue({} as CryptoKey),
      verify: vi.fn().mockResolvedValue(true),
    };
    vi.stubGlobal('crypto', { subtle });
    expect(await verifyOfflineQr(token(), { ...bundle, changedTicketIds: [TICKET] }))
      .toEqual({ valid: false, code: 'TICKET_NOT_IN_OFFLINE_SNAPSHOT' });
  });
});
