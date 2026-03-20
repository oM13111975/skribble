using System.Collections.Concurrent;
using Skribble.Api.Models;

namespace Skribble.Api.Services
{
    public class GameManagerService
    {
        private readonly ConcurrentDictionary<string, Room> _rooms = new();
        private readonly List<string> _wordList = new() { 
            "apple", "banana", "car", "dog", "house", "tree", "computer", "ocean", "mountain", "sun",
            "pizza", "guitar", "elephant", "airplane", "castle", "bridge", "robot", "butterfly", "star",
            "rocket", "basketball", "diamond", "fire", "ice", "ghost", "sword", "shield", "dragon",
            "penguin", "camera", "train", "ship", "island", "moon", "book", "clock", "watch", "shoe",
            "glasses", "phone", "television", "radio", "spider", "snake", "tiger", "lion", "bear",
            "coffee", "tea", "cake", "cookie", "cat", "bird", "fish", "frog", "turtle", "crab"
        };

        public IEnumerable<Room> GetAllRooms() => _rooms.Values;

        public Room? GetRoom(string roomId)
        {
            _rooms.TryGetValue(roomId, out var room);
            return room;
        }

        public Room? GetRoomByConnectionId(string connectionId)
        {
            return _rooms.Values.FirstOrDefault(r => r.Players.Any(p => p.ConnectionId == connectionId));
        }

        public Room CreateRoom(string roomName)
        {
            var roomId = Guid.NewGuid().ToString().Substring(0, 6);
            var room = new Room { RoomId = roomId, RoomName = roomName };
            _rooms.TryAdd(roomId, room);
            return room;
        }

        public Room? JoinRoom(string roomId, Player player)
        {
            if (_rooms.TryGetValue(roomId, out var room))
            {
                if (!room.Players.Any(p => p.Username == player.Username))
                {
                    room.Players.Add(player);
                }
                return room;
            }
            return null;
        }

        public Room? LeaveRoom(string connectionId)
        {
            foreach (var room in _rooms.Values)
            {
                var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
                if (player != null)
                {
                    room.Players.Remove(player);
                    if (room.Players.Count == 0)
                    {
                        _rooms.TryRemove(room.RoomId, out _);
                    }
                    else if (room.CurrentDrawerId == connectionId)
                    {
                        // Hub will handle the drawer leaving
                    }
                    return room;
                }
            }
            return null;
        }

        public string GetRandomWord(Room room)
        {
            var random = new Random();
            var availableWords = _wordList.Where(w => !room.UsedWords.Contains(w)).ToList();
            
            // If we ran out of words (unlikely but possible), clear the history
            if (availableWords.Count == 0)
            {
                room.UsedWords.Clear();
                availableWords = _wordList;
            }

            var selectedWord = availableWords[random.Next(availableWords.Count)];
            room.UsedWords.Add(selectedWord);
            return selectedWord;
        }

        public string GetMaskedWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return string.Empty;

            var chars = word.ToCharArray();
            var masked = new char[chars.Length];
            for (int i = 0; i < chars.Length; i++) masked[i] = '_';

            if (chars.Length > 2)
            {
                var random = new Random();
                // Reveal about 30% of letters, at least 1
                int revealCount = Math.Max(1, (int)Math.Ceiling(chars.Length * 0.3));
                var indices = Enumerable.Range(0, chars.Length).OrderBy(x => random.Next()).Take(revealCount).ToList();
                foreach (var idx in indices)
                {
                    masked[idx] = chars[idx];
                }
            }
            
            return new string(masked);
        }

        public int LevenshteinDistance(string s, string t)
        {
            if (string.IsNullOrEmpty(s)) return string.IsNullOrEmpty(t) ? 0 : t.Length;
            if (string.IsNullOrEmpty(t)) return s.Length;

            int n = s.Length;
            int m = t.Length;
            int[,] d = new int[n + 1, m + 1];

            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;

            for (int j = 1; j <= m; j++)
            {
                for (int i = 1; i <= n; i++)
                {
                    int cost = (s[i - 1] == t[j - 1]) ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                }
            }
            return d[n, m];
        }
    }
}
