#pragma warning disable 649
using System.Collections.Generic;
using System.Linq;
using Unity.Editor.Tasks.Logging;
using UnityEditor;
using UnityEngine;

namespace Unity.VersionControl.Git.UI
{
    using IO;

    class LfsLocksModificationProcessor : UnityEditor.AssetModificationProcessor
    {
        private static ILogging Logger = LogHelper.GetLogger<LfsLocksModificationProcessor>();
        private static IRepository repository;
        private static IPlatform platform;
        private static IGitEnvironment environment;

        private static Dictionary<SPath, GitLock> locks = new Dictionary<SPath, GitLock>();
        private static CacheUpdateEvent lastLocksChangedEvent;
        private static string loggedInUser;

        public static void Initialize(IGitEnvironment env, IPlatform plat)
        {
            environment = env;
            platform = plat;
            //platform.Keychain.ConnectionsChanged += UserMayHaveChanged;

            // we need to do this to get the initial user information up front
            //UserMayHaveChanged();

            repository = environment.Repository;
            loggedInUser = ResolveCurrentUser();
            UnityShim.Editor_finishedDefaultHeaderGUI += InspectorHeaderFinished;

            if (repository != null)
            {
                repository.LocksChanged += RepositoryOnLocksChanged;
                repository.CheckAndRaiseEventsIfCacheNewer(CacheType.GitLocks, lastLocksChangedEvent);
            }
        }

        // Resolve the current user so our own locks are not treated as "locked by someone else".
        // The LFS lock owner on the server (e.g. a Forgejo login like "mt") does NOT necessarily
        // match git's user.name (which is a display name). Prefer an explicit `lfs.lockUser`,
        // fall back to user.name. (A fully server-authoritative option is `git lfs locks --verify`.)
        private static string ResolveCurrentUser()
        {
            string user = RunGitConfig("lfs.lockUser");
            if (string.IsNullOrEmpty(user))
                user = RunGitConfig("user.name");
            return string.IsNullOrEmpty(user) ? null : user;
        }

        private static string RunGitConfig(string key)
        {
            try
            {
                string repoDir = System.IO.Directory.GetParent(Application.dataPath).FullName;
                var psi = new System.Diagnostics.ProcessStartInfo("git", "config --get " + key)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = repoDir,
                };
                if (System.IO.Path.PathSeparator == ':')
                {
                    string current = psi.EnvironmentVariables.ContainsKey("PATH")
                        ? psi.EnvironmentVariables["PATH"]
                        : System.Environment.GetEnvironmentVariable("PATH");
                    psi.EnvironmentVariables["PATH"] = "/opt/homebrew/bin:/usr/local/bin" + (string.IsNullOrEmpty(current) ? "" : (":" + current));
                }
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    return string.IsNullOrEmpty(output) ? null : output.Trim();
                }
            }
            catch
            {
                return null;
            }
        }

        public static string[] OnWillSaveAssets(string[] paths)
        {
            return paths;
        }

        public static AssetMoveResult OnWillMoveAsset(string oldPath, string newPath)
        {
            return IsLockedBySomeoneElse(oldPath) || IsLockedBySomeoneElse(newPath) ? AssetMoveResult.FailedMove : AssetMoveResult.DidNotMove;
        }

        public static AssetDeleteResult OnWillDeleteAsset(string assetPath, RemoveAssetOptions option)
        {
            return IsLockedBySomeoneElse(assetPath) ? AssetDeleteResult.FailedDelete : AssetDeleteResult.DidNotDelete;
        }

        // Returns true if this file can be edited by this user
        public static bool IsOpenForEdit(string assetPath, out string message)
        {
            var lck = GetLock(assetPath);
            bool canEdit = true;
            if (assetPath.EndsWith(".meta"))
            {
                canEdit &= !IsLockedBySomeoneElse(lck);
                assetPath = assetPath.TrimEnd(".meta");
            }
            canEdit &= !IsLockedBySomeoneElse(lck);
            message = !canEdit ? string.Format("File is locked for editing by {0}", lck.Value.Owner.Name) : null;
            return canEdit;
        }

        private static void RepositoryOnLocksChanged(CacheUpdateEvent cacheUpdateEvent)
        {
            if (!lastLocksChangedEvent.Equals(cacheUpdateEvent))
            {
                lastLocksChangedEvent = cacheUpdateEvent;
                locks = repository.CurrentLocks.ToDictionary(gitLock => gitLock.Path);
            }
        }

        private static void UserMayHaveChanged()
        {
            //loggedInUser = platform.Keychain.Connections.Select(x => x.Username).FirstOrDefault();
        }

        private static bool IsLockedBySomeoneElse(GitLock? lck)
        {
            return lck.HasValue && !lck.Value.Owner.Name.Equals(loggedInUser);
        }

        private static bool IsLockedBySomeoneElse(string assetPath)
        {
            return IsLockedBySomeoneElse(GetLock(assetPath));
        }

        private static GitLock? GetLock(string assetPath)
        {
            if (repository == null)
                return null;

            GitLock lck;
            var repositoryPath = assetPath.ToSPath().RelativeToRepository(environment);
            if (locks.TryGetValue(repositoryPath, out lck))
                return lck;
            return null;
        }

        private static void InspectorHeaderFinished(UnityEditor.Editor editor)
        {
            string message = "";
            if (!IsOpenForEdit(AssetDatabase.GetAssetPath(editor.target), out message))
            {
                var enabled = GUI.enabled;
                GUI.enabled = true;
                GUILayout.BeginVertical();
                {
                    GUILayout.Space(9);
                    GUILayout.BeginHorizontal();
                    {
                        GUILayout.BeginVertical(GUILayout.Width(32));
                        {
                            GUILayout.Label(Utility.GetIcon("big-logo.png", "big-logo@2x.png", Utility.IsDarkTheme), GUILayout.Width(32), GUILayout.Height(32));
                        }
                        GUILayout.EndVertical();

                        GUILayout.BeginVertical();
                        {
                            GUILayout.Space(9);
                            GUILayout.Label(message, Styles.HeaderBranchLabelStyle);
                        }
                        GUILayout.EndVertical();
                    }
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndVertical();
                GUI.enabled = enabled;
            }

        }
    }
}
