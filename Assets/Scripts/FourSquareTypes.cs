// File: FourSquareTypes.cs
using UnityEngine;
using System.Collections.Generic;

public enum SquareRole
{
    King = 4,
    Queen = 3,
    Jack = 2,
    Peasant = 1,
    Spectator = 0
}

[System.Serializable] // Makes it visible in the Unity Inspector when used on scripts
public class FourSquarePlayer
{
    public string playerId;
    public string playerName;
    public SquareRole currentRole;
    public int score;
    public int eliminationsCount;
    public int knockoutsCount;

    public FourSquarePlayer(string id, string name, SquareRole initialRole)
    {
        playerId = id;
        playerName = name;
        currentRole = initialRole;
        score = 0;
        eliminationsCount = 0;
        knockoutsCount = 0;
    }
}

public static class MatchResults
{
    private static readonly Dictionary<string, FourSquarePlayer> players =
        new Dictionary<string, FourSquarePlayer>();

    public static IEnumerable<FourSquarePlayer> Players => players.Values;

    public static void Clear() => players.Clear();

    public static void Capture(IEnumerable<FourSquarePlayer> currentPlayers)
    {
        foreach (FourSquarePlayer player in currentPlayers)
        {
            if (player == null || string.IsNullOrEmpty(player.playerId))
                continue;

            if (!players.TryGetValue(player.playerId, out FourSquarePlayer result))
            {
                result = new FourSquarePlayer(player.playerId, player.playerName, player.currentRole);
                players.Add(player.playerId, result);
            }

            result.playerName = player.playerName;
            result.currentRole = player.currentRole;
            result.score = player.score;
            result.eliminationsCount = player.eliminationsCount;
            result.knockoutsCount = player.knockoutsCount;
        }
    }
}