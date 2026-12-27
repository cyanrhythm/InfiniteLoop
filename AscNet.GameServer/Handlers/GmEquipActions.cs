using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.Table.V2.share.equip;
using AscNet.Table.V2.share.teamrecommend;

namespace AscNet.GameServer.Handlers
{
    public static class GmEquipActions
    {
        private static readonly int[] WeaponResonanceSkills = [102, 101, 103];

        public static string ApplyStandardWeaponResonances(Session session)
        {
            Dictionary<uint, EquipTable> equipRows = TableReaderV2.Parse<EquipTable>().ToDictionary(row => (uint)row.Id);
            Dictionary<uint, EquipResonanceTable> resonanceRows = TableReaderV2.Parse<EquipResonanceTable>().ToDictionary(row => (uint)row.Id);
            List<TeamRecommendBaseCharacterTable> recommendations = TableReaderV2.Parse<TeamRecommendBaseCharacterTable>();
            HashSet<uint> ownedCharacters = session.character.Characters.Select(character => character.Id).ToHashSet();
            List<EquipData> changed = [];
            List<string> skipped = [];
            int eligible = 0;
            foreach (EquipData equip in session.character.Equips)
            {
                if (!equipRows.TryGetValue(equip.TemplateId, out EquipTable? row) || row.Site != 0)
                    continue;
                if (!resonanceRows.TryGetValue(equip.TemplateId, out EquipResonanceTable? resonanceRow)
                    || !resonanceRow.WeaponSkillPoolId.Any(pool => pool > 0))
                    continue;
                eligible++;
                int boundCharacter = equip.CharacterId;
                if (boundCharacter <= 0 || !ownedCharacters.Contains((uint)boundCharacter))
                {
                    boundCharacter = recommendations
                        .Where(entry => entry.WeaponId == equip.TemplateId && ownedCharacters.Contains((uint)entry.CharacterId))
                        .Select(entry => entry.CharacterId)
                        .FirstOrDefault();
                }
                if (boundCharacter <= 0)
                {
                    skipped.Add($"#{equip.Id} {row.Name}（无绑定角色）");
                    continue;
                }
                equip.ResonanceInfo ??= [];
                equip.ResonanceInfo.RemoveAll(resonance => resonance.Slot is >= 1 and <= 3);
                for (int slot = 1; slot <= 3; slot++)
                {
                    equip.ResonanceInfo.Add(new ResonanceInfo
                    {
                        Slot = slot,
                        Type = EquipResonanceType.WeaponSkill,
                        CharacterId = boundCharacter,
                        TemplateId = WeaponResonanceSkills[slot - 1],
                    });
                    session.PendingEquipResonances.Remove((equip.Id, slot));
                }
                equip.UnconfirmedResonanceInfo?.RemoveAll(resonance => resonance.Slot is >= 1 and <= 3);
                equip.ResonanceInfo = equip.ResonanceInfo.OrderBy(resonance => resonance.Slot).ToList();
                changed.Add(equip);
            }
            if (changed.Count > 0)
            {
                session.character.SaveChecked();
                session.SendPush(new NotifyEquipDataList { EquipDataList = changed });
            }
            string message = $"已为 {changed.Count} 把可共鸣武器设置三个共鸣（死线计时 102 / 零落耀光 101 / 超算闪电 103）";
            int withoutSlots = session.character.Equips.Count(equip => equipRows.TryGetValue(equip.TemplateId, out EquipTable? row)
                && row.Site == 0 && !changed.Contains(equip) && !skipped.Any(entry => entry.StartsWith($"#{equip.Id} ")));
            if (withoutSlots > 0)
                message += $"；{withoutSlots} 把低星武器没有武器共鸣槽位，已跳过";
            if (skipped.Count > 0)
                message += $"；{skipped.Count} 把跳过：{string.Join("，", skipped.Take(5))}";
            return message + "。";
        }
    }
}
