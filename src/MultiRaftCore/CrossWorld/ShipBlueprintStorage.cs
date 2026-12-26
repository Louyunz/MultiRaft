using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using MultiRaftCore.Core;

namespace MultiRaftCore.CrossWorld
{
    /// <summary>
    /// Persistent local disk storage for .mrship cross-world ship archives.
    /// </summary>
    public static class ShipBlueprintStorage
    {
        public const string FileExtension = ".mrship";

        public static string GetBlueprintsDirectory()
        {
            string dir = null;
            try
            {
                if (!string.IsNullOrEmpty(SaveAndLoad.WorldPath))
                {
                    string trimmed = SaveAndLoad.WorldPath.TrimEnd('\\', '/');
                    DirectoryInfo parent = Directory.GetParent(trimmed);
                    if (parent != null)
                    {
                        dir = Path.Combine(parent.FullName, "MultiRaftBlueprints");
                    }
                }
            }
            catch
            {
                dir = null;
            }

            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.Combine(Paths.BepInExRootPath, "MultiRaftBlueprints");
            }

            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        public static string SaveBlueprint(ShipBlueprintData data)
        {
            if (data == null || data.Meta == null)
            {
                throw new ArgumentNullException("data");
            }
            string safeId = ShipBlueprintCodec.SanitizeId(data.Meta.BlueprintId);
            data.Meta.BlueprintId = safeId;
            byte[] encoded = ShipBlueprintCodec.Encode(data);
            return WriteAtomic(safeId, encoded);
        }

        public static string SaveRawBlueprint(string blueprintId, byte[] rawBytes)
        {
            ShipBlueprintMeta meta;
            if (!ShipBlueprintCodec.TryReadMeta(rawBytes, out meta))
            {
                throw new InvalidDataException("Invalid .mrship blueprint payload.");
            }
            string safeId = ShipBlueprintCodec.SanitizeId(
                !string.IsNullOrEmpty(meta.BlueprintId) ? meta.BlueprintId : blueprintId);
            return WriteAtomic(safeId, rawBytes);
        }

        public static List<ShipBlueprintMeta> ListBlueprintMetas()
        {
            List<ShipBlueprintMeta> list = new List<ShipBlueprintMeta>();
            try
            {
                string dir = GetBlueprintsDirectory();
                string[] files = Directory.GetFiles(dir, "*" + FileExtension);
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(files[i]);
                        ShipBlueprintMeta meta;
                        if (ShipBlueprintCodec.TryReadMeta(bytes, out meta))
                        {
                            if (string.IsNullOrEmpty(meta.BlueprintId))
                            {
                                meta.BlueprintId = Path.GetFileNameWithoutExtension(files[i]);
                            }
                            list.Add(meta);
                        }
                    }
                    catch (Exception ex)
                    {
                        ModLog.Warning($"[ShipBlueprintStorage] Failed to read metadata from '{files[i]}': {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("[ShipBlueprintStorage] Failed to list blueprints: " + ex.Message);
            }

            list.Sort((a, b) => b.SavedUtcTicks.CompareTo(a.SavedUtcTicks));
            return list;
        }

        public static bool TryLoadBlueprint(string blueprintId, out byte[] rawBytes, out ShipBlueprintData data)
        {
            rawBytes = null;
            data = null;
            if (string.IsNullOrEmpty(blueprintId))
            {
                return false;
            }
            try
            {
                string path = GetFilePath(blueprintId);
                if (!File.Exists(path))
                {
                    return false;
                }
                rawBytes = File.ReadAllBytes(path);
                return ShipBlueprintCodec.TryDecode(rawBytes, out data);
            }
            catch (Exception ex)
            {
                ModLog.Warning($"[ShipBlueprintStorage] Failed to load blueprint '{blueprintId}': {ex.Message}");
                rawBytes = null;
                data = null;
                return false;
            }
        }

        public static bool DeleteBlueprint(string blueprintId)
        {
            if (string.IsNullOrEmpty(blueprintId))
            {
                return false;
            }
            try
            {
                string path = GetFilePath(blueprintId);
                if (File.Exists(path))
                {
                    File.Delete(path);
                    ModLog.Info($"[ShipBlueprintStorage] Deleted blueprint '{blueprintId}'.");
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning($"[ShipBlueprintStorage] Failed to delete blueprint '{blueprintId}': {ex.Message}");
            }
            return false;
        }

        private static string GetFilePath(string blueprintId)
        {
            string safeId = ShipBlueprintCodec.SanitizeId(blueprintId);
            return Path.Combine(GetBlueprintsDirectory(), safeId + FileExtension);
        }

        private static string WriteAtomic(string safeId, byte[] bytes)
        {
            string finalPath = Path.Combine(GetBlueprintsDirectory(), safeId + FileExtension);
            string tempPath = finalPath + ".tmp";
            File.WriteAllBytes(tempPath, bytes);
            if (File.Exists(finalPath))
            {
                File.Delete(finalPath);
            }
            File.Move(tempPath, finalPath);
            ModLog.Info($"[ShipBlueprintStorage] Saved blueprint '{safeId}' ({bytes.Length / 1024f:F1} KB) -> {finalPath}");
            return finalPath;
        }
    }
}
