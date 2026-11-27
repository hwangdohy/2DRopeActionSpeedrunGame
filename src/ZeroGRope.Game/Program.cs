namespace ZeroGRope.Game;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var game = new ZeroGRopeGame();
        game.Run();
    }
}
