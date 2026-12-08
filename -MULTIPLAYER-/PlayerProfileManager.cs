using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using UnityEngine;

// Owned by the persistent MultiplayerManager. Call these methods on Unity's main thread.
public sealed class PlayerProfileManager {
    private const string ProfileKey = "playerProfile";
    public const int XpPerLevel = 100;
    public static int LevelFor(int xp) => 1 + xp / XpPerLevel;

    [Serializable]
    private sealed class Profile {
        public int grace;
        public int malice;
        public int totalXp;
        public int equippedHaloId;
        public List<int> ownedHaloIds = new List<int> { 0 };
        public List<string> rewardedRounds = new List<string>();
    }

    private Profile profile;
    private string playerId;
    private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
    public bool IsLoaded => profile != null && AuthenticationService.Instance.IsSignedIn &&
        playerId == AuthenticationService.Instance.PlayerId;
    private Profile Current => IsLoaded ? profile : throw new InvalidOperationException("Player profile is loading.");
    public int Grace => Current.grace;
    public int Malice => Current.malice;
    public int TotalXp => Current.totalXp;
    public int Level => LevelFor(TotalXp);
    public int XpIntoLevel => TotalXp % XpPerLevel;
    public int EquippedHaloId => Current.equippedHaloId;
    public bool OwnsHalo(int id) => Current.ownedHaloIds.Contains(id);
    public event Action Changed;

    public Task LoadAsync() => UpdateAsync(null);

    [Serializable] private class Reward {
        public string round;
        public int grace, malice, xp;
    }
    [Serializable] private class Pending {
        public List<Reward> rewards = new List<Reward>();
    }
    private readonly SemaphoreSlim delivery = new SemaphoreSlim(1);
    private static Pending ReadPending(string key) => PlayerPrefs.HasKey(key)
        ? JsonUtility.FromJson<Pending>(PlayerPrefs.GetString(key)) : new Pending();

    public void QueueReward(string round, int grace, int malice, int xp) {
        string key = "pendingRewards." + AuthenticationService.Instance.PlayerId;
        var pending = ReadPending(key);
        if (!pending.rewards.Exists(r => r.round == round)) {
            pending.rewards.Add(new Reward { round = round, grace = grace, malice = malice, xp = xp });
            PlayerPrefs.SetString(key, JsonUtility.ToJson(pending));
            PlayerPrefs.Save();
        }
        RetryPendingRewards();
    }

    public async void RetryPendingRewards() {
        await delivery.WaitAsync();
        try {
            string account = AuthenticationService.Instance.PlayerId;
            string key = "pendingRewards." + account;
            while (AuthenticationService.Instance.PlayerId == account) {
                var pending = ReadPending(key);
                if (pending.rewards.Count == 0) return;
                var r = pending.rewards[0];
                await AwardRoundAsync(r.round, r.grace, r.malice, r.xp);
                pending = ReadPending(key);
                pending.rewards.RemoveAll(entry => entry.round == r.round);
                if (pending.rewards.Count == 0) PlayerPrefs.DeleteKey(key);
                else PlayerPrefs.SetString(key, JsonUtility.ToJson(pending));
                PlayerPrefs.Save();
            }
        } catch (Exception error) {
            Debug.LogWarning($"Round reward is pending: {error.Message}");
        } finally {
            delivery.Release();
        }
    }

    private Task AwardRoundAsync(string roundId, int grace, int malice, int xp) {
        if (string.IsNullOrWhiteSpace(roundId) || grace < 0 || malice < 0 || xp < 0)
            throw new ArgumentException("A round ID and nonnegative rewards are required.");
        return UpdateAsync(data => {
            if (data.rewardedRounds.Contains(roundId)) return false;
            checked {
                data.grace += grace;
                data.malice += malice;
                data.totalXp += xp;
            }
            data.rewardedRounds.Add(roundId);
            return true;
        });
    }

    public Task EquipHaloAsync(int id) => UpdateAsync(data => {
        if (!data.ownedHaloIds.Contains(id)) throw new InvalidOperationException("Halo is locked.");
        if (data.equippedHaloId == id) return false;
        data.equippedHaloId = id;
        return true;
    });

    // Prices and eligibility come from the caller's cosmetic catalog.
    public Task UnlockHaloAsync(int id, int graceCost = 0, int maliceCost = 0) {
        if (id < 0 || graceCost < 0 || maliceCost < 0) throw new ArgumentOutOfRangeException();
        return UpdateAsync(data => {
            if (data.ownedHaloIds.Contains(id)) return false;
            if (data.grace < graceCost || data.malice < maliceCost)
                throw new InvalidOperationException("Insufficient currency.");
            data.grace -= graceCost;
            data.malice -= maliceCost;
            data.ownedHaloIds.Add(id);
            return true;
        });
    }

    private async Task UpdateAsync(Func<Profile, bool> change) {
        await gate.WaitAsync();
        try {
            if (change == null && IsLoaded) return;
            var auth = AuthenticationService.Instance;
            if (!auth.IsSignedIn) throw new InvalidOperationException("Sign-in is required.");
            string account = auth.PlayerId;
            var store = CloudSaveService.Instance.Data.Player;
            var values = await store.LoadAsync(new HashSet<string> { ProfileKey });
            bool exists = values.TryGetValue(ProfileKey, out var item);
            Profile next = exists ? JsonUtility.FromJson<Profile>(item.Value.GetAs<string>()) : new Profile();
            if (next == null || next.grace < 0 || next.malice < 0 || next.totalXp < 0)
                throw new InvalidOperationException("Invalid saved player profile.");
            next.ownedHaloIds ??= new List<int>();
            if (!next.ownedHaloIds.Contains(0)) next.ownedHaloIds.Add(0);
            next.rewardedRounds ??= new List<string>();
            if (auth.PlayerId != account) throw new InvalidOperationException("Account changed during load.");
            if (change?.Invoke(next) == true || !exists) {
                var data = new Dictionary<string, SaveItem> {
                    { ProfileKey, new SaveItem(JsonUtility.ToJson(next), exists ? item.WriteLock : null) }
                };
                await store.SaveAsync(data);
            }
            if (auth.PlayerId != account) throw new InvalidOperationException("Account changed during save.");
            profile = next;
            playerId = account;
        } finally {
            gate.Release();
        }
        Changed?.Invoke();
    }
}
