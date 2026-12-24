import { Navigate, useParams } from 'react-router-dom';
import { setCurrentOrganizationId } from '../shared/organizationContext';

/** Compatibility route: old event Team URLs open the organizer members screen for that org. */
export default function EventTeamPage() {
  const { orgId } = useParams();
  if (orgId) setCurrentOrganizationId(orgId);
  return <Navigate to="/my-events/members" replace />;
}
