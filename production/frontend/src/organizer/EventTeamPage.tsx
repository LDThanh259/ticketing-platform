import { Navigate, useParams } from 'react-router-dom';
import { getCurrentOrganizationId } from '../shared/organizationContext';

/** Compatibility route for the old organizer and event team URLs. */
export default function EventTeamPage() {
  const { orgId: routeOrgId } = useParams();
  const orgId = routeOrgId || getCurrentOrganizationId();
  const target = orgId ? `/admin/orgs?orgId=${encodeURIComponent(orgId)}` : '/admin/orgs';
  return <Navigate to={target} replace />;
}
