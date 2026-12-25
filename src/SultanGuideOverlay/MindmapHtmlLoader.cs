using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using BepInEx;

namespace SultanGuideOverlay
{
    internal static class MindmapHtmlLoader
    {
        private static readonly object SyncRoot = new();

        public static volatile bool IsLoading;
        public static volatile bool IsLoaded;
        public static volatile int LoadGeneration;
        public static string ErrorMessage { get; private set; } = string.Empty;
        public static string ResolvedPath { get; private set; } = string.Empty;
        public static MindmapDatabase Database { get; private set; }

        public static string ResolveMindmapHtmlPath()
        {
            string configured = Plugin.MindmapHtmlPath?.Value?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(configured))
            {
                if (configured.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                {
                    configured = configured
                        .Substring("file:///".Length)
                        .Replace("%20", " ")
                        .Replace('/', Path.DirectorySeparatorChar);
                }
                if (File.Exists(configured))
                {
                    return configured;
                }
            }

            string pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty;
            string[] candidates =
            {
                Path.Combine(Paths.GameRootPath, "SultanGuideTools", "output", "sultan_mindmap.html"),
                Path.Combine(pluginDir, "sultan_mindmap.html"),
                Path.Combine(pluginDir, "..", "..", "..", "SultanGuideTools", "output", "sultan_mindmap.html")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = candidates[i];
                if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }

            return !string.IsNullOrEmpty(configured) ? configured : candidates[0];
        }

        public static void BeginLoadAsync()
        {
            lock (SyncRoot)
            {
                if (IsLoading)
                {
                    return;
                }
                IsLoading = true;
                ErrorMessage = string.Empty;
            }

            var worker = new Thread(LoadWorker)
            {
                IsBackground = true,
                Name = "SultanGuideOverlay.MindmapLoader"
            };
            worker.Start();
        }

        private static void LoadWorker()
        {
            var sw = Stopwatch.StartNew();
            string path = ResolveMindmapHtmlPath();
            ResolvedPath = path;

            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    throw new FileNotFoundException($"未找到思维导图文件: {path}");
                }

                var db = ParseFromHtml(path);
                sw.Stop();
                db.SourcePath = path;
                db.LoadMs = sw.ElapsedMilliseconds;

                lock (SyncRoot)
                {
                    Database = db;
                    ErrorMessage = string.Empty;
                    IsLoaded = true;
                    IsLoading = false;
                    LoadGeneration++;
                }

                Plugin.LoggerInstance?.LogInfo(
                    $"Loaded sultan_mindmap.html in {db.LoadMs}ms: Nodes={db.Nodes.Count}, Edges={db.Edges.Count}, Prereqs={db.Prereqs.Count}, Chars={db.Characters.Count}, Quests={db.MetaQuests.Count}, Mods={db.Mods.Count}"
                );
            }
            catch (Exception ex)
            {
                sw.Stop();
                lock (SyncRoot)
                {
                    ErrorMessage = ex.Message;
                    IsLoading = false;
                    LoadGeneration++;
                }
                Plugin.LoggerInstance?.LogError($"Failed to load mindmap HTML ({path}): {ex}");
            }
        }

        private static MindmapDatabase ParseFromHtml(string path)
        {
            var db = new MindmapDatabase();

            const string prefixNodes = "const NODES = ";
            const string prefixEdges = "const EDGES = ";
            const string prefixPrereqs = "const PREREQS = ";
            const string prefixChars = "const CHARACTERS = ";
            const string prefixQuests = "const META_QUESTS = ";
            const string prefixMods = "const MODS = ";

            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length < 16 || line[0] != 'c')
                {
                    continue;
                }

                if (line.StartsWith(prefixNodes, StringComparison.Ordinal))
                {
                    ParseNodes(ExtractJsonPayload(line, prefixNodes.Length), db);
                }
                else if (line.StartsWith(prefixEdges, StringComparison.Ordinal))
                {
                    ParseEdges(ExtractJsonPayload(line, prefixEdges.Length), db);
                }
                else if (line.StartsWith(prefixPrereqs, StringComparison.Ordinal))
                {
                    ParsePrereqs(ExtractJsonPayload(line, prefixPrereqs.Length), db);
                }
                else if (line.StartsWith(prefixChars, StringComparison.Ordinal))
                {
                    ParseCharacters(ExtractJsonPayload(line, prefixChars.Length), db);
                }
                else if (line.StartsWith(prefixQuests, StringComparison.Ordinal))
                {
                    ParseMetaQuests(ExtractJsonPayload(line, prefixQuests.Length), db);
                }
                else if (line.StartsWith(prefixMods, StringComparison.Ordinal))
                {
                    ParseMods(ExtractJsonPayload(line, prefixMods.Length), db);
                    break; // MODS is the last embedded dataset line
                }
            }

            if (db.Nodes.Count == 0)
            {
                throw new InvalidDataException("未能从 HTML 中解析出 const NODES 数据，请确认文件为 SultanGuideTools 生成的 sultan_mindmap.html。");
            }

            return db;
        }

        private static string ExtractJsonPayload(string line, int prefixLen)
        {
            int end = line.Length;
            while (end > prefixLen && (line[end - 1] == ';' || char.IsWhiteSpace(line[end - 1])))
            {
                end--;
            }
            return line.Substring(prefixLen, end - prefixLen);
        }

        private static void ParseNodes(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;

                var node = new MindmapNode
                {
                    Uid = GetString(el, "u", prop.Name),
                    Id = GetInt(el, "i"),
                    Type = GetString(el, "t"),
                    Name = GetString(el, "n"),
                    Group = GetString(el, "g"),
                    Source = GetString(el, "s", "v"),
                    Mod = GetString(el, "m"),
                    PrimaryCharacter = GetString(el, "pc"),
                    Text = GetString(el, "tx"),
                    Condition = GetString(el, "c")
                };

                ReadStringList(el, "ch", node.Characters);
                ReadStringList(el, "tp", node.Tips);
                ReadStringList(el, "ef", node.Effects);
                ReadStringList(el, "rc", node.Requirements);

                if (el.TryGetProperty("op", out var opArr) && opArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var opEl in opArr.EnumerateArray())
                    {
                        if (opEl.ValueKind != JsonValueKind.Object) continue;
                        var group = new MindmapOptionGroup
                        {
                            Prompt = GetString(opEl, "prompt")
                        };
                        if (opEl.TryGetProperty("items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var itemEl in itemsArr.EnumerateArray())
                            {
                                if (itemEl.ValueKind != JsonValueKind.Object) continue;
                                var item = new MindmapOptionItem
                                {
                                    Text = GetString(itemEl, "text")
                                };
                                ReadStringList(itemEl, "effects", item.Effects);
                                group.Items.Add(item);
                            }
                        }
                        node.Options.Add(group);
                    }
                }

                db.Nodes[node.Uid] = node;
                if (node.Type == "rite") db.Rites.Add(node);
                else if (node.Type == "event") db.Events.Add(node);
                else if (node.Type == "over") db.Endings.Add(node);
            }
        }

        private static void ParseEdges(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array) continue;
                int len = row.GetArrayLength();
                if (len < 3) continue;

                var edge = new MindmapEdge
                {
                    From = GetArrayString(row, 0),
                    To = GetArrayString(row, 1),
                    Rel = GetArrayString(row, 2),
                    Choice = len > 3 ? GetArrayString(row, 3) : string.Empty,
                    Condition = len > 4 ? GetArrayString(row, 4) : string.Empty,
                    Mod = len > 5 ? GetArrayString(row, 5) : string.Empty,
                    EffectSummary = len > 6 ? GetArrayString(row, 6) : string.Empty
                };

                db.Edges.Add(edge);

                if (!db.OutMap.TryGetValue(edge.From, out var outList))
                {
                    outList = new List<MindmapEdge>();
                    db.OutMap[edge.From] = outList;
                }
                outList.Add(edge);

                if (!db.InMap.TryGetValue(edge.To, out var inList))
                {
                    inList = new List<MindmapEdge>();
                    db.InMap[edge.To] = inList;
                }
                inList.Add(edge);
            }
        }

        private static void ParsePrereqs(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array) continue;
                int len = row.GetArrayLength();
                if (len < 3) continue;

                var prereq = new MindmapPrereq
                {
                    From = GetArrayString(row, 0),
                    To = GetArrayString(row, 1),
                    Rel = GetArrayString(row, 2),
                    Choice = len > 3 ? GetArrayString(row, 3) : string.Empty,
                    Condition = len > 4 ? GetArrayString(row, 4) : string.Empty,
                    Via = len > 5 ? GetArrayString(row, 5) : string.Empty,
                    Mod = len > 6 ? GetArrayString(row, 6) : string.Empty
                };

                db.Prereqs.Add(prereq);
                if (!db.PreInMap.TryGetValue(prereq.To, out var list))
                {
                    list = new List<MindmapPrereq>();
                    db.PreInMap[prereq.To] = list;
                }
                list.Add(prereq);
            }
        }

        private static void ParseCharacters(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var ch = new MindmapCharacter
                {
                    Name = GetString(el, "n"),
                    Title = GetString(el, "ti"),
                    RiteCount = GetInt(el, "rc"),
                    EventCount = GetInt(el, "ec"),
                    OverCount = GetInt(el, "oc")
                };
                ReadStringList(el, "us", ch.NodeUids);
                if (string.IsNullOrEmpty(ch.Name)) continue;

                db.Characters.Add(ch);
                db.CharMap[ch.Name] = ch;
            }
        }

        private static void ParseMetaQuests(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var q = new MindmapMetaQuest
                {
                    Id = GetInt(el, "id"),
                    Kind = GetString(el, "kind"),
                    Name = GetString(el, "name"),
                    Text = GetString(el, "text"),
                    PreId = GetInt(el, "pre"),
                    UpgradePoint = GetInt(el, "upgrade_point"),
                    Src = GetString(el, "src", "vanilla"),
                    Mod = GetString(el, "mod")
                };
                ReadStringList(el, "targets", q.Targets);
                db.MetaQuests.Add(q);
            }
        }

        private static void ParseMods(string json, MindmapDatabase db)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;

            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                db.Mods.Add(new MindmapMod
                {
                    Name = GetString(el, "name"),
                    AddedRites = GetInt(el, "added_rites"),
                    AddedEvents = GetInt(el, "added_events"),
                    AddedEndings = GetInt(el, "added_endings"),
                    AddedQuests = GetInt(el, "added_quests"),
                    ModifiedVanilla = GetInt(el, "modified_vanilla"),
                    Total = GetInt(el, "total")
                });
            }
        }

        private static string GetString(JsonElement obj, string prop, string fallback = "")
        {
            if (obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String)
            {
                return val.GetString() ?? fallback;
            }
            return fallback;
        }

        private static int GetInt(JsonElement obj, string prop)
        {
            if (obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int num))
            {
                return num;
            }
            return 0;
        }

        private static string GetArrayString(JsonElement arr, int index)
        {
            var el = arr[index];
            return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : string.Empty;
        }

        private static void ReadStringList(JsonElement obj, string prop, List<string> target)
        {
            if (!obj.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string s = item.GetString();
                    if (!string.IsNullOrEmpty(s)) target.Add(s);
                }
            }
        }
    }
}
