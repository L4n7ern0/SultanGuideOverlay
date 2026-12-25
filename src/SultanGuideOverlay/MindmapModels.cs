using System;
using System.Collections.Generic;

namespace SultanGuideOverlay
{
    internal sealed class MindmapOptionItem
    {
        public string Text { get; set; } = string.Empty;
        public List<string> Effects { get; } = new();
    }

    internal sealed class MindmapOptionGroup
    {
        public string Prompt { get; set; } = string.Empty;
        public List<MindmapOptionItem> Items { get; } = new();
    }

    internal sealed class MindmapNode
    {
        public string Uid { get; set; } = string.Empty;
        public int Id { get; set; }
        public string Type { get; set; } = string.Empty; // "rite" | "event" | "over"
        public string Name { get; set; } = string.Empty;
        public string Group { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty; // "v" | "m" | "vm"
        public string Mod { get; set; } = string.Empty;
        public string PrimaryCharacter { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string Condition { get; set; } = string.Empty;

        public List<string> Characters { get; } = new();
        public List<string> Tips { get; } = new();
        public List<string> Effects { get; } = new();
        public List<string> Requirements { get; } = new();
        public List<MindmapOptionGroup> Options { get; } = new();

        public bool IsModAdded => string.Equals(Source, "m", StringComparison.OrdinalIgnoreCase);
        public bool IsModModified => string.Equals(Source, "vm", StringComparison.OrdinalIgnoreCase);
        public bool IsVanillaOnly => string.Equals(Source, "v", StringComparison.OrdinalIgnoreCase);

        public string TypeLabel => Type switch
        {
            "rite" => "仪式",
            "event" => "事件",
            "over" => "结局",
            _ => Type
        };

        public string SourceLabel => Source switch
        {
            "m" => string.IsNullOrEmpty(Mod) ? "Mod新增" : $"Mod: {Mod}",
            "vm" => string.IsNullOrEmpty(Mod) ? "原版+Mod修改" : $"原版+Mod({Mod})",
            _ => "原版"
        };
    }

    internal sealed class MindmapEdge
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Rel { get; set; } = string.Empty;
        public string Choice { get; set; } = string.Empty;
        public string Condition { get; set; } = string.Empty;
        public string Mod { get; set; } = string.Empty;
        public string EffectSummary { get; set; } = string.Empty;
    }

    internal sealed class MindmapPrereq
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public string Rel { get; set; } = string.Empty;
        public string Choice { get; set; } = string.Empty;
        public string Condition { get; set; } = string.Empty;
        public string Via { get; set; } = string.Empty;
        public string Mod { get; set; } = string.Empty;
    }

    internal sealed class MindmapCharacter
    {
        public string Name { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int RiteCount { get; set; }
        public int EventCount { get; set; }
        public int OverCount { get; set; }
        public List<string> NodeUids { get; } = new();
    }

    internal sealed class MindmapMetaQuest
    {
        public int Id { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public int PreId { get; set; }
        public int UpgradePoint { get; set; }
        public string Src { get; set; } = string.Empty;
        public string Mod { get; set; } = string.Empty;
        public List<string> Targets { get; } = new();
    }

    internal sealed class MindmapMod
    {
        public string Name { get; set; } = string.Empty;
        public int AddedRites { get; set; }
        public int AddedEvents { get; set; }
        public int AddedEndings { get; set; }
        public int AddedQuests { get; set; }
        public int ModifiedVanilla { get; set; }
        public int Total { get; set; }
    }

    internal enum SourceFilterMode
    {
        All = 0,
        VanillaOnly = 1,
        ModRelated = 2
    }

    internal sealed class MindmapDatabase
    {
        public Dictionary<string, MindmapNode> Nodes { get; } = new(StringComparer.Ordinal);
        public List<MindmapNode> Rites { get; } = new();
        public List<MindmapNode> Events { get; } = new();
        public List<MindmapNode> Endings { get; } = new();

        public List<MindmapEdge> Edges { get; } = new();
        public List<MindmapPrereq> Prereqs { get; } = new();
        public List<MindmapCharacter> Characters { get; } = new();
        public Dictionary<string, MindmapCharacter> CharMap { get; } = new(StringComparer.Ordinal);
        public List<MindmapMetaQuest> MetaQuests { get; } = new();
        public List<MindmapMod> Mods { get; } = new();

        public Dictionary<string, List<MindmapEdge>> OutMap { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<MindmapEdge>> InMap { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<MindmapPrereq>> PreInMap { get; } = new(StringComparer.Ordinal);

        public string SourcePath { get; set; } = string.Empty;
        public long LoadMs { get; set; }

        public bool TryGetNode(string uid, out MindmapNode node)
        {
            if (string.IsNullOrEmpty(uid))
            {
                node = null;
                return false;
            }
            return Nodes.TryGetValue(uid, out node);
        }

        public bool TryGetByRiteId(int riteId, out MindmapNode node) => TryGetNode($"rite:{riteId}", out node);
        public bool TryGetByEventId(int eventId, out MindmapNode node) => TryGetNode($"event:{eventId}", out node);
        public bool TryGetByEndingId(int endingId, out MindmapNode node) => TryGetNode($"over:{endingId}", out node);

        public static bool MatchesSource(MindmapNode node, SourceFilterMode filter)
        {
            return filter switch
            {
                SourceFilterMode.VanillaOnly => node.IsVanillaOnly,
                SourceFilterMode.ModRelated => node.IsModAdded || node.IsModModified,
                _ => true
            };
        }

        public static bool MatchesQuery(MindmapNode node, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            string q = query.Trim();
            if (node.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.Uid.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.PrimaryCharacter.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.Mod.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (node.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            for (int i = 0; i < node.Characters.Count; i++)
            {
                if (node.Characters[i].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            for (int i = 0; i < node.Tips.Count; i++)
            {
                if (node.Tips[i].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        public static string TranslateRel(string rel)
        {
            return rel switch
            {
                "enables_event" => "触发事件",
                "enables_rite" => "开启仪式",
                "triggers_ending" => "达成结局",
                "prereq_flag" => "标记前置",
                "prereq_counter" => "计数前置",
                "prereq_card" => "卡牌前置",
                _ => string.IsNullOrEmpty(rel) ? "关联" : rel
            };
        }
    }
}
