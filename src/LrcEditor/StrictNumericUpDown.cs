// NumericUpDown that refuses typed text outside its range or not a number. The field shows the old value again
// instead of clamping the typed value to Minimum or Maximum.
using System.Globalization;

namespace LrcEditor;

public sealed class StrictNumericUpDown : NumericUpDown
{
    protected override void ValidateEditText()
    {
        if (decimal.TryParse(Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var typed) &&
            typed >= Minimum && typed <= Maximum)
        {
            base.ValidateEditText();
            return;
        }
        // UpdateEditText parses the text first while UserEdit is set, which would clamp the refused value.
        UserEdit = false;
        UpdateEditText();
    }
}
