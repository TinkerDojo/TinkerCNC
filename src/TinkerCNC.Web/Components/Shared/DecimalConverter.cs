using System.Globalization;
using System.Numerics;
using MudBlazor;

namespace TinkerCNC.Web.Components.Shared;

/// <summary>
/// A number as it is written in a field: with a point, and typed with a point or a comma, whatever the language. Both
/// mean the decimals: nobody types thousands of millimetres, and a comma read as one between thousands would move
/// the tool ten times as far. Anything else is no number (null).
/// </summary>
public sealed class DecimalConverter<TNumber> : IReversibleConverter<TNumber?, string?> where TNumber : struct, INumber<TNumber>
{
    private const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

    public string? Convert(TNumber? input) => input?.ToString(null, CultureInfo.InvariantCulture);

    public TNumber? ConvertBack(string? input) =>
        TNumber.TryParse(input?.Replace(',', '.'), Styles, CultureInfo.InvariantCulture, out var number) && TNumber.IsFinite(number) ? number : null;
}
