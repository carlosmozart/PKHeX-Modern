using System;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// TID e SID como o jogo mostra: da Gen 7 em diante, o ID de 32 bits vira um TID de 6 digitos e um SID de 4
/// (<see cref="TrainerIDFormat.SixDigit"/>); antes, TID16 e SID16 de 5 digitos (Gen 1 e 2 sem SID). Vale para
/// o save, para Pokemon (pelo jogo de origem: um Pokemon da Gen 3 num save de Sword continua com 5 digitos) e
/// para cartoes de evento. Os limites impedem que TID7 + SID7 passem de 32 bits (o Core voltaria o SID a 0).
/// </summary>
public static class TrainerIds
{
    public static bool IsSixDigit(ITrainerID32 tr) => tr.TrainerIDDisplayFormat == TrainerIDFormat.SixDigit;
    public static bool HasSID(ITrainerID32 tr) => tr.TrainerIDDisplayFormat != TrainerIDFormat.SixteenBitSingle;

    public static uint MaxTID(ITrainerID32 tr) => IsSixDigit(tr)
        ? (uint)Math.Min(999_999, uint.MaxValue - ((ulong)tr.GetDisplaySID() * 1_000_000))
        : ushort.MaxValue;

    public static uint MaxSID(ITrainerID32 tr) => IsSixDigit(tr)
        ? (uint)Math.Min(4294, (uint.MaxValue - tr.GetDisplayTID()) / 1_000_000)
        : ushort.MaxValue;

    /// <summary>Formato do NumericUpDown: 6/4 digitos ou 5/5, com zeros a esquerda como no jogo.</summary>
    public static string TIDFormat(ITrainerID32 tr) => IsSixDigit(tr) ? "000000" : "00000";
    public static string SIDFormat(ITrainerID32 tr) => IsSixDigit(tr) ? "0000" : "00000";

    public static string TIDText(ITrainerID32 tr) => tr.GetDisplayTID().ToString(tr.TrainerIDDisplayFormat.GetTrainerIDFormatStringTID());
    public static string SIDText(ITrainerID32 tr) => tr.GetDisplaySID().ToString(tr.TrainerIDDisplayFormat.GetTrainerIDFormatStringSID());

    public static void SetTID(ITrainerID32 tr, decimal value) => tr.SetDisplayTID((uint)Math.Clamp(value, 0, MaxTID(tr)));
    public static void SetSID(ITrainerID32 tr, decimal value) => tr.SetDisplaySID((uint)Math.Clamp(value, 0, MaxSID(tr)));
}
