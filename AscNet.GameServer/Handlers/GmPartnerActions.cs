namespace AscNet.GameServer.Handlers
{
    public static class GmPartnerActions
    {
        public static string GrantExclusivePartnersMaxed(Session session) => PartnerModule.GrantExclusivePartnersMaxed(session);
    }
}
