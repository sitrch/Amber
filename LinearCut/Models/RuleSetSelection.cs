using System.Collections.Generic;
using System.Linq;
using Amber.Shared.Models;

namespace LinearCut.Models
{
    /// <summary>
    /// Логика режима «Несколько» для наборов правил (порт из StageFiller).
    /// Обычно включён только один набор; при MultiSelectEnabled разрешено несколько.
    /// </summary>
    public class RuleSetSelection
    {
        private readonly IList<RuleSet> _ruleSets;

        public RuleSetSelection(IList<RuleSet> ruleSets)
        {
            _ruleSets = ruleSets;
        }

        public bool MultiSelectEnabled { get; set; }

        public int EnabledRuleSetCount => _ruleSets.Count(rs => rs.IsEnabled);
        public bool HasMultipleRuleSetsEnabled => EnabledRuleSetCount > 1;

        public void SetEnabled(RuleSet rs, bool enabled)
        {
            rs.IsEnabled = enabled;
            if (enabled && !MultiSelectEnabled)
                foreach (var other in _ruleSets.Where(r => !ReferenceEquals(r, rs) && r.IsEnabled))
                    other.IsEnabled = false;
        }

        public void ResetMultiSelect()
        {
            MultiSelectEnabled = false;
        }
    }
}
