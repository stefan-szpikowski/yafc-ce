using System;

namespace Yafc.Model;

/// <summary>
/// A group of production pages that are solved together, as one model. A page is in at most one group (<see cref="ProjectPage.groupGuid"/>), and a
/// group without pages is removed.
/// </summary>
public class PageGroup : ModelObject<Project> {
    public PageGroup(Project project, Guid guid = default) : base(project) => this.guid = guid == default ? Guid.NewGuid() : guid;

    public Guid guid { get; }
    public string name { get; set; } = "";
}
