namespace Skribble.Api.Models
{
    public class Player
    {
        public string ConnectionId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public int Score { get; set; } = 0;
        public bool HasGuessedWord { get; set; } = false;
        public bool IsDrawer { get; set; } = false;
    }

    public class Room
    {
        public string RoomId { get; set; } = string.Empty;
        public string RoomName { get; set; } = string.Empty;
        public List<Player> Players { get; set; } = new();
        public bool GameStarted { get; set; } = false;
        public bool IsRoundActive { get; set; } = false;
        public int CurrentRound { get; set; } = 0;
        public int TotalRounds { get; set; } = 3; // Default 3 rounds
        public int NextDrawerIndex { get; set; } = 0;
        public string CurrentWord { get; set; } = string.Empty;
        public HashSet<string> UsedWords { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string CurrentDrawerId { get; set; } = string.Empty; // ConnectionId of the drawer
        public DateTime RoundEndTime { get; set; }
    }
}
