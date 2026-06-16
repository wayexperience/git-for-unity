using UnityEditor;

namespace Unity.VersionControl.Git.UI
{
    // The repository watcher only watches the .git directory, so working-tree changes made through
    // Unity (creating/saving/deleting assets) don't refresh the Changes/status view until a git
    // operation or a manual refresh. Unity already tells us when assets change, so use that to
    // refresh git status (and locks). Debounced, because OnPostprocessAllAssets fires often.
    class GitWorkingTreeRefresh : UnityEditor.AssetPostprocessor
    {
        private static double dueTime = -1;
        private static bool hooked;

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (importedAssets.Length == 0 && deletedAssets.Length == 0 && movedAssets.Length == 0)
                return;

            dueTime = EditorApplication.timeSinceStartup + 0.75; // coalesce bursts of imports
            if (!hooked)
            {
                EditorApplication.update += Tick;
                hooked = true;
            }
        }

        private static void Tick()
        {
            if (dueTime < 0 || EditorApplication.timeSinceStartup < dueTime)
                return;

            dueTime = -1;
            EditorApplication.update -= Tick;
            hooked = false;

            try
            {
                var manager = EntryPoint.ApplicationManager;
                var repository = manager != null && manager.Environment != null ? manager.Environment.Repository : null;
                if (repository != null)
                {
                    repository.Refresh(CacheType.GitStatus);
                    repository.Refresh(CacheType.GitLocks);
                }
            }
            catch
            {
                // never let a refresh attempt break asset post-processing
            }
        }
    }
}
