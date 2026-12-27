using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.Table.V2.share.partner;

namespace AscNet.GameServer.Handlers
{
    internal partial class PartnerModule
    {
        private static int PartnerSkillMax(int skillId) =>
            TableReaderV2.Parse<PartnerSkillEffectTable>()
                .Where(row => row.SkillId == skillId).Select(row => row.Level).DefaultIfEmpty(0).Max();

        private static int PartnerFullStars(List<PartnerQualityTable> rows, int quality) =>
            rows.Where(row => row.Quality <= quality)
                .Select(row => row.StarCostChipCount.LastOrDefault(value => value > 0))
                .LastOrDefault(value => value > 0);

        private static void ApplyPartnerQuality(PartnerData partner, List<PartnerQualityTable> rows, PartnerQualityTable row, bool atFullStars)
        {
            partner.Quality = row.Quality;
            partner.StarSchedule = PartnerFullStars(rows, atFullStars ? row.Quality : row.Quality - 1);
            int excess = partner.SkillList.Count(skill => skill.Type == 2 && skill.IsWear) - row.SkillColumnCount;
            foreach (PartnerSkillData skill in Enumerable.Reverse(partner.SkillList)
                .Where(skill => skill.Type == 2 && skill.IsWear).Take(Math.Max(0, excess)))
                skill.IsWear = false;
        }

        internal static bool TryMaxOutPartner(PartnerData partner, out string error)
        {
            List<PartnerQualityTable> rows = TableReaderV2.Parse<PartnerQualityTable>()
                .Where(row => row.PartnerId == partner.TemplateId).OrderBy(row => row.Quality).ToList();
            PartnerBreakThroughTable? top = TableReaderV2.Parse<PartnerBreakThroughTable>()
                .Where(row => row.PartnerId == partner.TemplateId).OrderBy(row => row.BreakTimes).LastOrDefault();
            if (rows.Count == 0 || top is null || partner.SkillList.Any(skill => PartnerSkillMax(skill.Id) == 0))
            {
                error = $"辅助机模板 {partner.TemplateId} 的表数据不完整";
                return false;
            }
            ApplyPartnerQuality(partner, rows, rows[^1], atFullStars: true);
            partner.BreakThrough = top.BreakTimes;
            partner.Level = top.LevelLimit;
            partner.Exp = 0;
            foreach (PartnerSkillData skill in partner.SkillList)
                skill.Level = PartnerSkillMax(skill.Id);
            foreach (PartnerSkillData skill in partner.SkillList.Where(skill => skill.Type == 1))
                skill.IsWear = true;
            int passiveSlots = rows[^1].SkillColumnCount;
            int wornPassive = 0;
            foreach (PartnerSkillData skill in partner.SkillList.Where(skill => skill.Type == 2))
                skill.IsWear = wornPassive++ < passiveSlots;
            error = string.Empty;
            return true;
        }

        internal static string GrantExclusivePartnersMaxed(Session session)
        {
            session.character.Partners ??= [];
            HashSet<uint> ownedCharacters = session.character.Characters.Select(character => character.Id).ToHashSet();
            HashSet<int> skillTemplateIds = TableReaderV2.Parse<PartnerSkillTable>().Select(row => row.PartnerId).ToHashSet();
            List<PartnerTable> exclusiveRows = TableReaderV2.Parse<PartnerTable>()
                .Where(row => row.RecommendCharacterId > 0
                    && row.RecommendCharacterId >= 0
                    && ownedCharacters.Contains((uint)row.RecommendCharacterId)
                    && skillTemplateIds.Contains(row.Id))
                .OrderBy(row => row.Id)
                .ToList();
            List<PartnerData> created = [];
            List<PartnerData> updatedExisting = [];
            List<PartnerData> carriedExisting = [];
            Dictionary<PartnerData, bool> carriedSet = new();
            List<string> errors = [];
            int maxed = 0;
            int assigned = 0;

            foreach (PartnerTable row in exclusiveRows)
            {
                List<PartnerData> instances = session.character.Partners
                    .Where(partner => partner.TemplateId == row.Id).ToList();
                bool isNew = instances.Count == 0;
                if (isNew)
                {
                    PartnerData partner = CreatePartner(AllocatePartnerId(session.character), row.Id);
                    session.character.Partners.Add(partner);
                    instances.Add(partner);
                }
                bool allMaxed = true;
                foreach (PartnerData partner in instances)
                {
                    if (TryMaxOutPartner(partner, out string error))
                    {
                        maxed++;
                        continue;
                    }
                    errors.Add(error);
                    allMaxed = false;
                    break;
                }
                if (!allMaxed)
                {
                    if (isNew)
                        foreach (PartnerData partner in instances)
                            session.character.Partners.Remove(partner);
                    continue;
                }
                if (isNew)
                    created.AddRange(instances);
                else
                    updatedExisting.AddRange(instances);

                PartnerData target = instances.FirstOrDefault(partner => partner.CharacterId == row.RecommendCharacterId) ?? instances[0];
                if (target.CharacterId != row.RecommendCharacterId)
                {
                    PartnerData? displaced = session.character.Partners
                        .FirstOrDefault(partner => partner.Id != target.Id && partner.CharacterId == row.RecommendCharacterId);
                    if (displaced is not null)
                    {
                        displaced.CharacterId = 0;
                        session.character.NormalizePartnerMainSkillForCarrier(displaced);
                        if (!created.Contains(displaced) && !updatedExisting.Contains(displaced))
                            carriedExisting.Add(displaced);
                    }
                    target.CharacterId = row.RecommendCharacterId;
                    session.character.NormalizePartnerMainSkillForCarrier(target);
                    assigned++;
                    if (!created.Contains(target))
                        carriedSet[target] = true;
                }
            }
            foreach (PartnerData partner in carriedSet.Keys)
            {
                if (!updatedExisting.Contains(partner) && !carriedExisting.Contains(partner))
                    carriedExisting.Add(partner);
            }
            if (created.Count == 0 && updatedExisting.Count == 0 && carriedExisting.Count == 0)
            {
                string noResult = errors.Count > 0
                    ? $"没有可发放的专属辅助机：{string.Join("；", errors)}"
                    : "没有找到可发放的专属辅助机。";
                return noResult;
            }

            session.character.SaveChecked();
            if (created.Count > 0)
                session.SendPush(new NotifyPartnerDataList
                {
                    PartnerDataList = created,
                    OperateTypes = Enumerable.Repeat(1, created.Count).ToList()
                });
            if (updatedExisting.Count > 0)
                session.SendPush(new NotifyPartnerDataList
                {
                    PartnerDataList = updatedExisting,
                    OperateTypes = Enumerable.Repeat(2, updatedExisting.Count).ToList()
                });
            if (carriedExisting.Count > 0)
                session.SendPush(new NotifyPartnerDataList
                {
                    PartnerDataList = carriedExisting,
                    OperateTypes = Enumerable.Repeat(3, carriedExisting.Count).ToList()
                });
            SyncArchive(session);
            string message = $"已为 {assigned} 个角色发放并装备专属辅助机（新建 {created.Count} 个，拉满 {maxed} 个）";
            if (errors.Count > 0)
                message += $"；失败 {errors.Count} 个：{string.Join("；", errors)}";
            return message + "。";
        }
    }
}
