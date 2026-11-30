namespace DesktopAppFresh
{
    internal static class RegistrationDraftStartupPolicy
    {
        public static bool ShouldResumeDraft(
            bool hasDealerSession,
            bool hasSavedDraft,
            bool hasDeviceContext,
            bool hasCompleteRegistrationSnapshot)
        {
            return hasDealerSession
                && hasSavedDraft
                && (!hasDeviceContext || !hasCompleteRegistrationSnapshot);
        }
    }
}
