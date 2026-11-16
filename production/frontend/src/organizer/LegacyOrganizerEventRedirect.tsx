import { useEffect, useState } from 'react';
import { Link, Navigate, useLocation, useParams } from 'react-router-dom';
import { LoadingState } from '../components/ui/LoadingState';
import { apiFetch } from '../shared/apiClient.v2';
import { getCurrentOrganizationId, setCurrentOrganizationId } from '../shared/organizationContext';

/** Redirect old event URLs into the organization-scoped route without losing the tab. */
export default function LegacyOrganizerEventRedirect() {
  const { eventId = '' } = useParams();
  const location = useLocation();
  const [organizationId, setOrganizationId] = useState(() => getCurrentOrganizationId() ?? '');
  const [error, setError] = useState(false);

  useEffect(() => {
    if (organizationId) {
      setCurrentOrganizationId(organizationId);
      return;
    }
    let active = true;
    void apiFetch<{ id: string; displayName: string }[]>('/api/v1/identity/my-organizations')
      .then((organizations) => {
        if (!active) return;
        const selected = organizations[0]?.id;
        if (selected) {
          setCurrentOrganizationId(selected);
          setOrganizationId(selected);
        } else {
          setError(true);
        }
      })
      .catch(() => {
        if (active) setError(true);
      });
    return () => {
      active = false;
    };
  }, [organizationId]);

  if (organizationId) {
    const legacyRoot = `/my-events/${eventId}`;
    const suffix = location.pathname.startsWith(legacyRoot)
      ? location.pathname.slice(legacyRoot.length)
      : '';
    return (
      <Navigate
        to={`/org/${encodeURIComponent(organizationId)}/events/${encodeURIComponent(eventId)}${suffix}${location.search}${location.hash}`}
        replace
      />
    );
  }
  if (error)
    return (
      <main className="p-6">
        <p role="alert" className="text-sm text-amber-100">
          Không thể xác định tổ chức cho liên kết cũ. Hãy mở sự kiện từ danh sách của bạn.
        </p>
        <Link className="mt-3 inline-block underline" to="/my-events">
          Sự kiện của tôi
        </Link>
      </main>
    );
  return (
    <main className="page">
      <LoadingState />
    </main>
  );
}
