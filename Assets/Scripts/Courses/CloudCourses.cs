using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using Unity.Services.Core;
using UnityEngine;
using PlayerData = Unity.Services.CloudSave.Models.Data.Player;

// Publishes courses with Unity Cloud Save so other players can run them.
//
// Every player signs in anonymously. A player's published courses are stored as Public player data
// (anyone can read it, only the owner can write it) under two keys:
//   "courses"        the courses as JSON
//   "coursesUpdated" when they were last changed (unix seconds)
// The lobby lists everyone's courses with a query on "coursesUpdated", which needs a Public player-data
// index on that key in the Unity Cloud dashboard (Cloud Save > Indexes).
public static class CloudCourses
{
    public const string CoursesKey = "courses";
    const string DeletedKey = "coursesDeleted";   // private: ids of deleted courses (CourseLibrary.Deleted)
    const string UpdatedKey = "coursesUpdated";
    // Unity Cloud Save allows 5 MiB of Public data per player. A course is about 1 kB, so this is thousands of courses.
    public const int MaxPublicBytes = 5 * 1024 * 1024;
    const int SafetyMargin = 16 * 1024;

    // One player publishes at most CloudLimits.MaxCourses, far more than anybody makes (2026-12-31). The lobby reads the players page by page (Unity gives at most 100 per query).
    const int PlayersPerPage = 100;
    const int MaxPages = 20;                // the newest 2000 players who published something
    const int MaxCommunityCourses = 2000;   // a guard so the lobby list stays quick

    static Task signInTask;

    public static string PlayerId => IsSignedIn ? AuthenticationService.Instance.PlayerId : "";

    public static bool IsSignedIn =>
        UnityServices.State == ServicesInitializationState.Initialized && AuthenticationService.Instance.IsSignedIn;

    public static Task SignInAsync()
    {
        // Also start again when an earlier sign-in finished but the services were reset since
        // (the Editor keeps static fields between Play sessions when domain reload is off)
        if (signInTask == null || signInTask.IsFaulted || signInTask.IsCanceled || (signInTask.IsCompleted && !IsSignedIn))
        {
            signInTask = SignIn();
        }
        return signInTask;
    }

    static async Task SignIn()
    {
        // Shared with the usage statistics (GameAnalytics), so the services start only once
        await GameAnalytics.EnsureServices();
        if (!AuthenticationService.Instance.IsSignedIn)
        {
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }
        Debug.Log("CloudCourses: signed in as " + AuthenticationService.Instance.PlayerId);
    }

    // Signs in as another player (CloudProgress). Everybody who asks for the sign-in meanwhile waits for the new one.
    // change: signs out and in; failed: gets what went wrong
    public static Task SwitchPlayerAsync(Func<Task> change, Action<Exception> failed)
    {
        async Task Switch()
        {
            try { await change(); }
            catch (Exception e) { failed(e); }
        }
        signInTask = Switch();
        return signInTask;
    }

    // Publishes the courses this player has made. Courses made with the same account on another computer are fetched
    // first (and the ones deleted there deleted here), so that one computer never wipes out the other's.
    public static async Task PublishMineAsync()
    {
        await SignInAsync();
        bool news = await FetchMineAsync();
        List<CourseData> myCourses = CourseLibrary.Mine();
        if (!news) return;
        string json = Text(myCourses);
        if (!FitsInCloud(json))
        {
            throw new InvalidOperationException("Your courses are over Unity Cloud's 5 MB limit. Delete some courses first.");
        }
        Dictionary<string, object> data = new Dictionary<string, object>
        {
            { CoursesKey, json },
            { UpdatedKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
        };
        await CloudSaveService.Instance.Data.Player.SaveAsync(data, new PlayerData.SaveOptions(new PlayerData.PublicWriteAccessClassOptions()));
    }

    // Makes the courses on this computer and in this player's cloud the same. True when the cloud must be told.
    static async Task<bool> FetchMineAsync()
    {
        var published = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { CoursesKey },
            new PlayerData.LoadOptions(new PlayerData.PublicReadAccessClassOptions()));
        var kept = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { DeletedKey });

        HashSet<string> deleted = CourseLibrary.Deleted(), deletedThere = new HashSet<string>();
        if (kept.TryGetValue(DeletedKey, out Item gone))
            deletedThere = JsonConvert.DeserializeObject<HashSet<string>>(gone.Value.GetAs<string>()) ?? deletedThere;
        bool newsHere = !deleted.IsSubsetOf(deletedThere), newsThere = !deletedThere.IsSubsetOf(deleted);
        deleted.UnionWith(deletedThere);
        if (newsThere) CourseLibrary.SetDeleted(deleted);

        Dictionary<string, CourseData> mine = new Dictionary<string, CourseData>();
        foreach (CourseData course in CourseLibrary.Mine())
        {
            if (string.IsNullOrEmpty(course.id)) continue;
            if (deletedThere.Contains(course.id)) CourseLibrary.DeleteMine(course.id);
            else mine[course.id] = course;
        }
        List<CourseData> there = published.TryGetValue(CoursesKey, out Item item)
            ? JsonConvert.DeserializeObject<List<CourseData>>(item.Value.GetAs<string>()) : null;
        int same = 0;
        foreach (CourseData course in there ?? new List<CourseData>())
        {
            if (course == null || course.controls == null || !course.MakeSafe() || deleted.Contains(course.id)) continue;
            course.Normalize();
            if (!mine.TryGetValue(course.id, out CourseData here) || here.editedAt < course.editedAt)
            {
                CourseLibrary.SaveMine(course);
                same++;
            }
            else if (here.editedAt == course.editedAt) same++;
        }
        if (newsHere)
            await CloudSaveService.Instance.Data.Player.SaveAsync(new Dictionary<string, object> { { DeletedKey, JsonConvert.SerializeObject(deleted) } });
        return there == null ? mine.Count > 0 : same != there.Count || same != CourseLibrary.Mine().Count;
    }

    // Every course other players have published, newest first. includeMine: this player's published courses too (the
    // Monday relay picks among everyone's relays, also the ones of the player whose game picks them).
    public static async Task<List<CourseData>> FetchCommunityAsync(bool includeMine = false)
    {
        await SignInAsync();
        List<EntityData> results = new List<EntityData>();
        for (int page = 0; page < MaxPages; page++)
        {
            Query query = new Query(
                new List<FieldFilter> { new FieldFilter(UpdatedKey, 0, FieldFilter.OpOptions.GT, false) },
                new HashSet<string> { CoursesKey, SharedMaps.SharedKey },
                page * PlayersPerPage,
                PlayersPerPage);
            List<EntityData> got = await CloudSaveService.Instance.Data.Player.QueryAsync(query, new PlayerData.QueryOptions());
            if (got == null) break;
            results.AddRange(got);
            if (got.Count < PlayersPerPage) break;
        }

        string me = PlayerId;
        List<CourseData> courses = new List<CourseData>();
        SharedMaps.BeginListing();
        foreach (EntityData entity in results)
        {
            if (entity.Data == null) continue;
            foreach (Item item in entity.Data)
            {
                if (item.Key == SharedMaps.SharedKey)
                {
                    // One player's unreadable list must not take everybody's courses with it
                    try
                    {
                        if (entity.Id == me) SharedMaps.MineListed(item.Value.GetAs<string>());   // on this computer already
                        else SharedMaps.AddListed(entity.Id, item.Value.GetAs<string>());
                    }
                    catch (Exception e) { Debug.LogWarning("CloudCourses: could not read a player's shared maps: " + e.Message); }
                    continue;
                }
                if (item.Key != CoursesKey || (entity.Id == me && !includeMine))
                {
                    continue;
                }
                try
                {
                    List<CourseData> theirs = JsonConvert.DeserializeObject<List<CourseData>>(item.Value.GetAs<string>());
                    if (theirs == null) continue;
                    List<CourseData> usable = new List<CourseData>();
                    foreach (CourseData course in theirs)
                    {
                        if (course == null || course.controls == null) continue;
                        // One unreadable or oversized course must not take the player's other courses with it,
                        // and nothing another player wrote is trusted as it is (CourseData.MakeSafe)
                        try
                        {
                            course.authorId = entity.Id;
                            if (!course.MakeSafe()) continue;
                            if (ChatFilter.RudeName(course.name)) continue;   // not shown to anyone until its maker has changed the name (RudeNames)
                            course.Normalize();
                            usable.Add(course);
                        }
                        catch (Exception e)
                        {
                            Debug.LogWarning("CloudCourses: skipped a course from " + entity.Id + ": " + e.Message);
                        }
                    }
                    if (usable.Count > CloudLimits.MaxCourses)
                    {
                        usable.Sort((a, b) => b.createdAt.CompareTo(a.createdAt));
                        usable.RemoveRange(CloudLimits.MaxCourses, usable.Count - CloudLimits.MaxCourses);
                    }
                    courses.AddRange(usable);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("CloudCourses: skipped unreadable courses from " + entity.Id + ": " + e.Message);
                }
            }
        }
        SharedMaps.Sync();   // downloads maps other players shared, in the background
        courses.Sort((a, b) => b.createdAt.CompareTo(a.createdAt));
        if (courses.Count > MaxCommunityCourses) courses.RemoveRange(MaxCommunityCourses, courses.Count - MaxCommunityCourses);
        return courses;
    }

    // Without what is not there (no fork, no out-of-bounds area ...): a course starts with those empty, so it is read back
    // the same, by older games too. (Zeros and false are kept: some fields start as something else.)
    static string Text(List<CourseData> courses) => JsonConvert.SerializeObject(courses, new JsonSerializerSettings
        { NullValueHandling = NullValueHandling.Ignore, ContractResolver = new NoEmptyLists() });

    class NoEmptyLists : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization how)
        {
            JsonProperty property = base.CreateProperty(member, how);
            if (member is FieldInfo field && typeof(ICollection).IsAssignableFrom(field.FieldType))
                property.ShouldSerialize = holder => field.GetValue(holder) is ICollection list && list.Count > 0;
            return property;
        }
    }

    // How much of the 5 MiB a list of courses takes when published
    public static int PublishedBytes(List<CourseData> courses)
    {
        return System.Text.Encoding.UTF8.GetByteCount(Text(courses));
    }

    static bool FitsInCloud(string json)
    {
        return System.Text.Encoding.UTF8.GetByteCount(json) <= MaxPublicBytes - SafetyMargin;
    }

    public static bool FitsInCloud(List<CourseData> courses)
    {
        return PublishedBytes(courses) <= MaxPublicBytes - SafetyMargin;
    }

    // A short explanation for the player when something went wrong
    public static string Describe(Exception e)
    {
        Exception inner = e is AggregateException aggregate && aggregate.InnerException != null ? aggregate.InnerException : e;
        string message = inner.Message ?? "";
        if (inner is InvalidOperationException)
        {
            return message;
        }
        if (message.IndexOf("index", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "The course list is not set up in Unity Cloud yet (missing index).";
        }
        if (inner is RequestFailedException || inner is ServicesInitializationException)
        {
            return "Could not reach Unity Cloud. Check the internet connection.";
        }
        return message;
    }
}
