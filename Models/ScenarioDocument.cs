using PermissionMaze.Engine;

namespace PermissionMaze.Models;

/// <summary>Senaryoların JSON olarak kaydedilen/yüklenen biçimi. Kip değerleri sekizlik metin olarak tutulur ("750").</summary>
public sealed class ScenarioDocument
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Adsız senaryo";
    public string? Description { get; set; }
    public List<ScenarioUser> Users { get; set; } = new();
    public List<ScenarioGroup> Groups { get; set; } = new();
    public List<ScenarioNode> Nodes { get; set; } = new();
    public List<ScenarioExpectation> Expectations { get; set; } = new();
}

public sealed class ScenarioUser
{
    public string Name { get; set; } = "";
    public int? Uid { get; set; }
    public string? PrimaryGroup { get; set; }
    public string? Home { get; set; }
    public string? FullName { get; set; }
}

public sealed class ScenarioGroup
{
    public string Name { get; set; } = "";
    public int? Gid { get; set; }
    public List<string> Members { get; set; } = new();
}

public sealed class ScenarioNode
{
    public string Path { get; set; } = "";
    /// <summary>"file" ya da "directory".</summary>
    public string Type { get; set; } = "file";
    public string Owner { get; set; } = "root";
    public string Group { get; set; } = "root";
    public string Mode { get; set; } = "644";
    public string? Content { get; set; }
    public bool Sensitive { get; set; }
}

/// <summary>Kullanıcının kendi senaryosuna eklediği doğrulanabilir güvenlik kuralı.</summary>
public sealed class ScenarioExpectation
{
    public string User { get; set; } = "";
    public string Path { get; set; } = "/";
    public AccessKind Access { get; set; }
    public bool Allowed { get; set; }
    public string? Label { get; set; }
}
