using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LLib.ScriptableObject
{
    using ScriptableObject = UnityEngine.ScriptableObject;
    
    public static class ScriptableObjectBuilder
    {
        private sealed class Plan<TSource, TAsset> where TAsset : ScriptableObject
        {
            public TSource Source;
            public TAsset Existing;
            public TAsset Staged;
            public TAsset Asset;
            public string CurrentPath;
            public string TargetPath;
        }

        public static bool TryBuild<TSource, TAsset>(
            string rootPath,
            string folderName,
            IEnumerable<TSource> sources,
            Func<TSource, TAsset, bool> isMatch,
            Func<TSource, string> getAssetName,
            Action<TSource, TAsset> onComplete)
            where TAsset : ScriptableObject
        {
            return BuildCore(rootPath, folderName, sources, isMatch, null, getAssetName, onComplete);
        }

        public static bool TryBuildByKey<TSource, TAsset, TKey>(
            string rootPath,
            string folderName,
            IEnumerable<TSource> sources,
            Func<TSource, TKey> sourceKey,
            Func<TAsset, TKey> assetKey,
            Func<TSource, string> getAssetName,
            Action<TSource, TAsset> onComplete,
            IEqualityComparer<TKey> comparer = null)
            where TAsset : ScriptableObject
        {
            if (sourceKey == null || assetKey == null)
            {
                Debug.LogError("Key selectors are required.");
                return false;
            }

            Dictionary<TKey, TAsset> index = null;

            var sourceKeys = new HashSet<TKey>(comparer ?? EqualityComparer<TKey>.Default);

            TAsset Resolve(TSource source, List<TAsset> assets)
            {
                if (index == null)
                {
                    index = new Dictionary<TKey, TAsset>(comparer ?? EqualityComparer<TKey>.Default);

                    foreach (TAsset asset in assets)
                    {
                        TKey key = assetKey(asset);
                        if (key == null || index.ContainsKey(key))
                            throw new InvalidOperationException("Existing asset key is null or duplicated: " +
                                                                asset.name);
                        index.Add(key, asset);
                    }
                }

                TKey sourceValue = sourceKey(source);

                if (sourceValue == null)
                    throw new ArgumentException("Source key must not be null.");

                if (!sourceKeys.Add(sourceValue))
                    throw new ArgumentException("Duplicate source key: " + sourceValue);

                return index.TryGetValue(sourceValue, out TAsset match) ? match : null;
            }

            return BuildCore(rootPath, folderName, sources, null, Resolve, getAssetName, onComplete);
        }

        private static bool BuildCore<TSource, TAsset>(
            string rootPath,
            string folderName,
            IEnumerable<TSource> sources,
            Func<TSource, TAsset, bool> isMatch,
            Func<TSource, List<TAsset>, TAsset> resolve,
            Func<TSource, string> getAssetName,
            Action<TSource, TAsset> onComplete)
            where TAsset : ScriptableObject
        {
            var plans = new List<Plan<TSource, TAsset>>();

            bool editing = false;

            try
            {
                // Validation
                if (sources == null || (isMatch == null && resolve == null) || getAssetName == null)
                {
                    Debug.LogError("Invalid build arguments.");
                    return false;
                }

                string folder = ValidateFolder(rootPath, folderName);

                var sourceList = new List<TSource>(sources);

                if (sourceList.Count == 0)
                    return true;

                // Find existing assets
                var existing = new List<TAsset>();
                var paths = new Dictionary<TAsset, string>();

                if (AssetDatabase.IsValidFolder(folder))
                {
                    foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(TAsset).Name, new[] { folder }))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        TAsset asset = AssetDatabase.LoadAssetAtPath<TAsset>(path);

                        if (asset == null || paths.ContainsKey(asset))
                            continue;

                        if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                            AssetDatabase.LoadMainAssetAtPath(path) != asset)
                        {
                            Debug.LogError("Only main .asset objects are supported: " + path);
                            return false;
                        }

                        existing.Add(asset);
                        paths.Add(asset, path);
                    }
                }

                // Create plans
                var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var used = new HashSet<TAsset>();

                foreach (TSource source in sourceList)
                {
                    string name = getAssetName(source);

                    if (!IsValidSegment(name))
                    {
                        Debug.LogError("Invalid asset name: " + name);
                        return false;
                    }

                    string target = folder + "/" + name + ".asset";

                    if (!targets.Add(target))
                    {
                        Debug.LogError("Duplicate target: " + target);
                        return false;
                    }

                    TAsset match = null;

                    if (resolve != null)
                    {
                        match = resolve(source, existing);
                    }
                    else
                    {
                        foreach (TAsset candidate in existing)
                        {
                            if (!isMatch(source, candidate))
                                continue;

                            if (match != null)
                            {
                                Debug.LogError("Multiple assets match: " + name);
                                return false;
                            }

                            match = candidate;
                        }
                    }

                    if (match != null && !used.Add(match))
                    {
                        Debug.LogError("Asset matched multiple sources: " + match.name);
                        return false;
                    }

                    string current = match == null ? null : paths[match];

                    Object occupant = AssetDatabase.LoadMainAssetAtPath(target);

                    if (occupant != null && occupant != match)
                    {
                        Debug.LogError("Target is occupied: " + target);
                        return false;
                    }

                    plans.Add(new Plan<TSource, TAsset>
                    {
                        Source = source,
                        Existing = match,
                        CurrentPath = current,
                        TargetPath = target
                    });
                }

                // Create staged objects
                foreach (var plan in plans)
                {
                    plan.Staged = plan.Existing == null
                        ? ScriptableObject.CreateInstance<TAsset>()
                        : Object.Instantiate(plan.Existing);

                    plan.Staged.name = System.IO.Path.GetFileNameWithoutExtension(plan.TargetPath);
                    plan.Staged.hideFlags = HideFlags.None;
                }

                // Apply
                EnsureFolder(folder);

                AssetDatabase.StartAssetEditing();
                editing = true;

                foreach (var plan in plans)
                {
                    if (plan.Existing == null)
                    {
                        AssetDatabase.CreateAsset(plan.Staged, plan.TargetPath);

                        if (!EditorUtility.IsPersistent(plan.Staged))
                        {
                            Debug.LogError("Create failed: " + plan.TargetPath);
                            return false;
                        }

                        plan.Asset = plan.Staged;
                    }
                    else
                    {
                        if (plan.CurrentPath != plan.TargetPath)
                        {
                            string error = AssetDatabase.MoveAsset(plan.CurrentPath, plan.TargetPath);

                            if (!string.IsNullOrEmpty(error))
                            {
                                Debug.LogError(error);
                                return false;
                            }
                        }

                        EditorUtility.CopySerialized(plan.Staged, plan.Existing);
                        EditorUtility.SetDirty(plan.Existing);

                        plan.Asset = plan.Existing;
                    }
                }

                AssetDatabase.StopAssetEditing();
                editing = false;

                // Complete
                foreach (var plan in plans)
                {
                    onComplete?.Invoke(plan.Source, plan.Asset);
                }

                AssetDatabase.SaveAssets();

                return true;
            }
            finally
            {
                if (editing)
                    AssetDatabase.StopAssetEditing();

                foreach (var plan in plans)
                {
                    if (plan.Staged != null && !EditorUtility.IsPersistent(plan.Staged))
                        Object.DestroyImmediate(plan.Staged);
                }
            }
        }

        private static string ValidateFolder(string root, string child)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(child))
                throw new ArgumentException("Root and folder name are required.");

            root = root.Replace('\\', '/').TrimEnd('/');
            child = child.Replace('\\', '/').TrimEnd('/');

            string[] parts = (root + "/" + child).Split('/');

            if (parts.Length < 2 || parts[0] != "Assets")
                throw new ArgumentException("Folder must be inside Assets.");

            for (int i = 1; i < parts.Length; i++)
            {
                if (!IsValidSegment(parts[i]))
                    throw new ArgumentException("Invalid folder path: " + root + "/" + child);
            }

            return string.Join("/", parts);
        }

        private static bool IsValidSegment(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value != value.Trim() ||
                value.EndsWith(".", StringComparison.Ordinal))
                return false;

            const string invalid = "/\\:*?\"<>|";

            foreach (char c in value)
            {
                if (c < 32 || invalid.IndexOf(c) >= 0)
                    return false;
            }

            return true;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            int slash = folder.LastIndexOf('/');
            if (slash < 0)
                throw new InvalidOperationException("Missing parent folder: " + folder);

            string parent = folder.Substring(0, slash);

            EnsureFolder(parent);

            string guid = AssetDatabase.CreateFolder(parent, folder.Substring(slash + 1));

            if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(folder))
                throw new InvalidOperationException("Failed to create folder: " + folder);
        }
    }
}