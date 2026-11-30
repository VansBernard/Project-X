import type { User } from '../context/AuthContext';

// Temporary troubleshooting access: Caden's dealer may view license status,
// while the page hides all license operation controls.
export function canViewCadenLicensesReadOnly(user: User | null): boolean {
  if (user?.roleName !== 'Dealer' || typeof window === 'undefined') {
    return false;
  }

  return window.localStorage.getItem('dealerSlug')?.trim().toLowerCase() === 'caden';
}
