using TMPro;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.UI
{
    // Keeps the untranslated source so changing language never translates an
    // already translated value. InputField values never receive this component.
    internal sealed class BloodlinkLocalizedLabel : MonoBehaviour
    {
        private TMP_Text label;
        private string source, rendered;
        private bool language;
        private void Awake() { label = GetComponent<TMP_Text>(); }
        private void OnEnable() { Refresh(); }
        private void LateUpdate() { Refresh(); }
        // Periodic callers pass the source again; comparing it here avoids the
        // write-translate-write cycle that rebuilt the text mesh on every refresh.
        internal void Set(string value)
        {
            if (label == null) label = GetComponent<TMP_Text>();
            if (label == null || value == source && rendered == label.text && language == BloodlinkLocalization.Portuguese) return;
            Render(value);
        }
        private void Refresh()
        {
            if (label == null) return;
            var changed = label.text != rendered;
            if (!changed && language == BloodlinkLocalization.Portuguese) return;
            Render(changed ? label.text : source);
        }
        private void Render(string value)
        {
            source = value;
            language = BloodlinkLocalization.Portuguese;
            rendered = BloodlinkLocalization.Text(source);
            if (label.text != rendered) label.text = rendered;
        }
    }
}
