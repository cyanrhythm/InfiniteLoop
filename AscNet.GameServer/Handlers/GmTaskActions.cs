namespace AscNet.GameServer.Handlers
{
    public static class GmTaskActions
    {
        public static string CompleteNoviceTasks(Session session) => TaskModule.CompleteNoviceTasks(session);
    }
}
