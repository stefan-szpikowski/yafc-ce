using System;
using System.Threading.Tasks;

namespace Yafc.Model;

/// <summary>Which goods the summary page shows.</summary>
public enum SummaryFilter {
    All,
    /// <summary>The goods that are not balanced, and the links of page groups with a problem.</summary>
    Issues,
    /// <summary>The goals of the pages (their desired products) and of the page groups.</summary>
    Goals,
}

public class Summary(ModelObject page) : ProjectPageContents(page) {

    public SummaryFilter filter { get; set; }

    [Obsolete("Replaced by filter", true)]
    public bool showOnlyIssues {
        set {
            if (value) {
                filter = SummaryFilter.Issues;
            }
        }
    }

    public override Task<string?> Solve(ProjectPage page) => Task.FromResult<string?>(null);
}
