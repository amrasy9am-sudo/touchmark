namespace Touchmark.Domain;

/// <summary>Ringgit are always rounded once, to the sen, half away from zero.</summary>
public static class Money
{
    public static decimal Sen(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    public static string Text(decimal value) => value.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
    public static string Quantity(decimal value) => value.ToString("#,##0.####", System.Globalization.CultureInfo.InvariantCulture);
}
