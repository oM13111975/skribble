using Microsoft.AspNetCore.SignalR;
using Skribble.Api.Models;
using Skribble.Api.Services;

namespace Skribble.Api.Hubs
{
    public class GameHub : Hub
    {
        private readonly GameManagerService _gameManager;

        public GameHub(GameManagerService gameManager)
        {
            _gameManager = gameManager;
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            await HandlePlayerLeave(Context.ConnectionId);
            await base.OnDisconnectedAsync(exception);
        }

        public async Task LeaveRoom(string roomId)
        {
            await HandlePlayerLeave(Context.ConnectionId);
        }

        private async Task HandlePlayerLeave(string connectionId)
        {
            var room = _gameManager.GetRoomByConnectionId(connectionId);
            if (room == null) return;

            var player = room.Players.FirstOrDefault(p => p.ConnectionId == connectionId);
            var username = player?.Username ?? "Unknown";
            bool wasDrawer = room.CurrentDrawerId == connectionId;

            var updatedRoom = _gameManager.LeaveRoom(connectionId);
            if (updatedRoom != null)
            {
                await Groups.RemoveFromGroupAsync(connectionId, updatedRoom.RoomId);
                await Clients.Group(updatedRoom.RoomId).SendAsync("UpdatePlayers", updatedRoom.Players);
                await Clients.Group(updatedRoom.RoomId).SendAsync("SystemMessage", $"{username} has left the room.");

                if (updatedRoom.GameStarted)
                {
                    if (updatedRoom.Players.Count < 2)
                    {
                        updatedRoom.GameStarted = false;
                        updatedRoom.IsRoundActive = false;
                        await Clients.Group(updatedRoom.RoomId).SendAsync("SystemMessage", "Not enough players to continue. Game ended.");
                        await Clients.Group(updatedRoom.RoomId).SendAsync("GameOver", updatedRoom.Players);
                    }
                    else if (wasDrawer && updatedRoom.IsRoundActive)
                    {
                        await Clients.Group(updatedRoom.RoomId).SendAsync("SystemMessage", "The drawer has left. Skipping round...");
                        await EndRound(updatedRoom.RoomId);
                    }
                    else if (updatedRoom.IsRoundActive)
                    {
                        // Check if all remaining non-drawers have guessed
                        var anyNonDrawers = updatedRoom.Players.Any(p => !p.IsDrawer);
                        var allGuessed = updatedRoom.Players.Where(p => !p.IsDrawer).All(p => p.HasGuessedWord);
                        
                        if (anyNonDrawers && allGuessed)
                        {
                            await EndRound(updatedRoom.RoomId);
                        }
                    }
                }
                
                await Clients.All.SendAsync("UpdateRooms", _gameManager.GetAllRooms());
            }
        }

        public async Task CreateRoom(string roomName, string username)
        {
            var room = _gameManager.CreateRoom(roomName);
            await JoinRoom(room.RoomId, username);
            await Clients.All.SendAsync("UpdateRooms", _gameManager.GetAllRooms());
        }

        public async Task JoinRoom(string roomId, string username)
        {
            var player = new Player
            {
                ConnectionId = Context.ConnectionId,
                Username = username,
                Score = 0
            };

            var room = _gameManager.JoinRoom(roomId, player);
            if (room != null)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, roomId);
                await Clients.Group(roomId).SendAsync("UpdatePlayers", room.Players);
                await Clients.Caller.SendAsync("JoinedRoom", room);
            }
            else
            {
                await Clients.Caller.SendAsync("Error", "Room not found");
            }
        }

        public async Task GetRooms()
        {
            await Clients.Caller.SendAsync("UpdateRooms", _gameManager.GetAllRooms());
        }

        public async Task StartGame(string roomId)
        {
            var room = _gameManager.GetRoom(roomId);
            if (room != null && room.Players.Count > 1)
            {
                room.GameStarted = true;
                room.CurrentRound = 0;
                room.NextDrawerIndex = 0;
                room.Players.ForEach(p => { p.Score = 0; });
                
                await StartNextRound(roomId);
            }
        }

        private async Task StartNextRound(string roomId)
        {
            var room = _gameManager.GetRoom(roomId);
            if (room == null) return;

            room.CurrentRound++;
            
            if (room.CurrentRound > room.TotalRounds)
            {
                // Game Over
                room.GameStarted = false;
                room.IsRoundActive = false;
                await Clients.Group(roomId).SendAsync("GameOver", room.Players.OrderByDescending(p => p.Score).ToList());
                return;
            }

            room.IsRoundActive = true;
            room.Players.ForEach(p => { p.HasGuessedWord = false; p.IsDrawer = false; });
            
            // Assign drawer circularly
            var drawerIndex = room.NextDrawerIndex % room.Players.Count;
            var drawer = room.Players[drawerIndex];
            drawer.IsDrawer = true;
            room.CurrentDrawerId = drawer.ConnectionId;
            room.NextDrawerIndex++;
            
            room.CurrentWord = _gameManager.GetRandomWord(room);
            room.RoundEndTime = DateTime.UtcNow.AddSeconds(60);

            await Clients.Group(roomId).SendAsync("RoundStarted", new { 
                round = room.CurrentRound,
                totalRounds = room.TotalRounds,
                endTime = room.RoundEndTime,
                wordHint = _gameManager.GetMaskedWord(room.CurrentWord),
                drawerName = drawer.Username
            });
            
            await Clients.Client(drawer.ConnectionId).SendAsync("YouAreDrawer", room.CurrentWord);
            await Clients.Group(roomId).SendAsync("UpdatePlayers", room.Players);
        }

        private async Task EndRound(string roomId)
        {
            var room = _gameManager.GetRoom(roomId);
            if (room == null || !room.IsRoundActive) return;

            room.IsRoundActive = false;
            
            await Clients.Group(roomId).SendAsync("RoundEnded", new {
                word = room.CurrentWord,
                leaderboard = room.Players.OrderByDescending(p => p.Score).ToList()
            });

            // Wait 5 seconds to show leaderboard, then start next round
            await Task.Delay(5000);
            
            // Re-fetch room to ensure people haven't all left
            if (_gameManager.GetRoom(roomId) != null)
            {
                await StartNextRound(roomId);
            }
        }

        public async Task SendMessage(string roomId, string message, string username)
        {
            var room = _gameManager.GetRoom(roomId);
            if (room != null && room.IsRoundActive)
            {
                var player = room.Players.FirstOrDefault(p => p.Username == username);
                if (player != null && !player.IsDrawer && message.ToLower() == room.CurrentWord.ToLower())
                {
                    if (!player.HasGuessedWord)
                    {
                        player.HasGuessedWord = true;
                        
                        // Calculate score based on time remaining
                        var timeRemaining = (room.RoundEndTime - DateTime.UtcNow).TotalSeconds;
                        int points = timeRemaining > 0 ? (int)(10 + (timeRemaining / 2)) : 10;
                        player.Score += points;
                        
                        var drawer = room.Players.FirstOrDefault(p => p.ConnectionId == room.CurrentDrawerId);
                        if (drawer != null) drawer.Score += 5;

                        await Clients.Group(roomId).SendAsync("UpdatePlayers", room.Players);
                        await Clients.Group(roomId).SendAsync("SystemMessage", $"{username} guessed the word!");

                        // Check if all non-drawers have guessed the word
                        var allGuessed = room.Players.Where(p => !p.IsDrawer).All(p => p.HasGuessedWord);
                        if (allGuessed)
                        {
                            await EndRound(roomId);
                        }
                    }
                }
                else
                {
                    // Check for near guess
                    if (player != null && !player.IsDrawer && !player.HasGuessedWord)
                    {
                        int distance = _gameManager.LevenshteinDistance(message.ToLower(), room.CurrentWord.ToLower());
                        if (distance <= 2 && message.Length >= 3)
                        {
                            await Clients.Caller.SendAsync("SystemMessage", $"'{message}' is very close!");
                        }
                    }
                    await Clients.Group(roomId).SendAsync("ReceiveMessage", username, message);
                }
            }
        }

        // --- Drawing Logic ---
        public async Task DrawLine(string roomId, double prevX, double prevY, double currentX, double currentY, string color, double size)
        {
            // Only broadcast to others in the room
            await Clients.Group(roomId).SendAsync("ReceiveDrawLine", prevX, prevY, currentX, currentY, color, size);
        }

        public async Task ClearCanvas(string roomId)
        {
            await Clients.Group(roomId).SendAsync("ReceiveClearCanvas");
        }
    }
}
