// Save de teste (Gen 5) que falha ao ler um slot de caixa, para simular uma leitura incompleta sem mexer no Core.
using System; using System.Collections.Generic; using System.IO; using PKHeX.Core;

/// <summary>Um Black/White que le as caixas ate <see cref="FailFrom"/> e depois lanca erro. O resto vem do SAV5BW.</summary>
public sealed class BrokenSave : SAV5
{
    private readonly SAV5BW _real; private readonly byte[] _data;
    private BrokenSave(byte[] data) : base(data) { _data = data; _real = new SAV5BW(data); }
    public static BrokenSave From(SaveFile sav, int failFrom) => new(sav.Write().ToArray()) { FailFrom = failFrom };
    /// <summary>Primeiro slot (contando todas as caixas) que nao da para ler.</summary>
    public int FailFrom { get; set; } = int.MaxValue;
    protected override PKM GetBoxSlot(int offset)
    {
        int index = (Math.DivRem(offset - GetBoxOffset(0), GetBoxOffset(1) - GetBoxOffset(0), out int rest) * BoxSlotCount) + (rest / SIZE_BOXSLOT);
        return index >= FailFrom ? throw new InvalidDataException("falha simulada") : base.GetBoxSlot(offset);
    }
    protected override BrokenSave CloneInternal() => new((byte[])_data.Clone()) { FailFrom = FailFrom };
    public override PersonalTable5BW Personal => _real.Personal;
    public override int MaxItemID => _real.MaxItemID;
    public override PlayerBag5BW Inventory => _real.Inventory;
    public override IReadOnlyList<BlockInfo> AllBlocks => _real.AllBlocks;
    public override MyItem5BW Items => _real.Items;
    public override Zukan5 Zukan => _real.Zukan;
    public override Misc5BW Misc => _real.Misc;
    public override MysteryBlock5 Mystery => _real.Mystery;
    public override Chatter5 Chatter => _real.Chatter;
    public override Daycare5 Daycare => _real.Daycare;
    public override BoxLayout5 BoxLayout => _real.BoxLayout;
    public override PlayerData5 PlayerData => _real.PlayerData;
    public override PlayerPosition5 PlayerPosition => _real.PlayerPosition;
    public override BattleSubwayPlay5 BattleSubwayPlay => _real.BattleSubwayPlay;
    public override BattleSubway5 BattleSubway => _real.BattleSubway;
    public override Entralink5BW Entralink => _real.Entralink;
    public override Musical5 Musical => _real.Musical;
    public override Encount5BW Encount => _real.Encount;
    public override UnityTower5 UnityTower => _real.UnityTower;
    public override SkinInfo5 SkinInfo => _real.SkinInfo;
    public override EventWork5BW EventWork => _real.EventWork;
    public override BattleBox5 BattleBox => _real.BattleBox;
    public override EntreeForest EntreeForest => _real.EntreeForest;
    public override GlobalLink5 GlobalLink => _real.GlobalLink;
    public override GTS5 GTS => _real.GTS;
    public override WhiteBlack5BW Forest => _real.Forest;
    public override AdventureInfo5 AdventureInfo => _real.AdventureInfo;
    public override Record5 Records => _real.Records;
    protected override int ExtBattleVideoNativeOffset => 0x4A000;
    protected override int ExtBattleVideoDownload1Offset => 0x4C000;
    protected override int ExtBattleVideoDownload2Offset => 0x4E000;
    protected override int ExtBattleVideoDownload3Offset => 0x50000;
    protected override int ExtCGearOffset => 0x52000;
    protected override int ExtBattleTestOffset => 0x55000;
    protected override int ExtMusicalDownloadOffset => 0x56000;
    protected override int ExtPokeDexSkinOffset => 0x76000;
    protected override int ExtHallOfFame1Offset => 0x7C800;
    protected override int ExtHallOfFame2Offset => 0x7E000;
    protected override int ExtLink1Offset => 0x7F800;
    protected override int ExtLink2Offset => 0x7FC00;
    public override int MusicalDownloadSize => MusicalShow5.SIZE_BW;
}
