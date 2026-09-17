import React from 'react';
import { useAuth } from './auth';

interface PermissionGuardProps {
  permissionKey?: string;
  roleName?: string;
  fallback?: React.ReactNode;
  children: React.ReactNode;
}

export function PermissionGuard({
  permissionKey,
  roleName,
  fallback = null,
  children,
}: PermissionGuardProps) {
  const { isAuthenticated, isLoading, sessionError, hasPermission, hasRole } = useAuth();

  if (isLoading || sessionError != null || !isAuthenticated) return null;

  if (permissionKey && !hasPermission(permissionKey)) {
    return <>{fallback}</>;
  }

  if (roleName && !hasRole(roleName)) {
    return <>{fallback}</>;
  }

  return <>{children}</>;
}
