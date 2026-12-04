using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// Gravacoes de slot que o app faz por conta propria (desfazer, Living Dex, creche, Pokedex).
/// Desde o PKHeX de 02/12/2026, <see cref="EntityImportSettings.None"/> grava literalmente, sem recalcular o checksum;
/// aqui fica o comportamento de antes: nao adapta ao save, nao mexe na Pokedex nem nos recordes, mas recalcula o checksum.
/// </summary>
public static class SlotWrite
{
    /// <summary>Grava o Pokemon como esta, so recalculando o checksum (o antigo <c>EntityImportSettings.None</c>).</summary>
    public static EntityImportSettings Exact { get; } = EntityImportSettings.FromFlags(EntityImportFlags.Checksum);

    /// <summary>Como <see cref="Exact"/>, registrando tambem na Pokedex do save.</summary>
    public static EntityImportSettings DexOnly { get; } = EntityImportSettings.FromFlags(EntityImportFlags.Checksum | EntityImportFlags.Dex);
}
