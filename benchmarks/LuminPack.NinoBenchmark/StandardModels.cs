// Adapted from the Nino benchmark suite. See LICENSE.Nino.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using LuminPack.Attribute;
using Nino.Core;
using MemoryPack;
using MessagePack;

#nullable disable
namespace LuminPack.NinoBenchmark.Workloads
{

    // Two payloads of the common serializer benchmarks, so these numbers can be set beside theirs.

    public enum MediaPlayer { Java, Flash }

    public enum ImageSize { Small, Large }

    /// <summary>jvm-serializers' Media (tpc/schema/media.proto), the payload every language's serializers are compared on.</summary>
    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class Media
    {
        [Key(0)] public string Uri;
        [Key(1)] public string Title;
        [Key(2)] public int Width;
        [Key(3)] public int Height;
        [Key(4)] public string Format;
        [Key(5)] public long Duration;
        [Key(6)] public long Size;
        [Key(7)] public int Bitrate;
        [Key(8)] public List<string> Persons;
        [Key(9)] public MediaPlayer Player;
        [Key(10)] public string Copyright;
    }

    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class Image
    {
        [Key(0)] public string Uri;
        [Key(1)] public string Title;
        [Key(2)] public int Width;
        [Key(3)] public int Height;
        [Key(4)] public ImageSize Size;
    }

    /// <summary>jvm-serializers' MediaContent with its standard values (StdMediaSerializer's test data).</summary>
    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class MediaContent
    {
        [Key(0)] public List<Image> Images;
        [Key(1)] public Media Media;

        /// <summary>Creates the standard fixed media content fixture.</summary>
        /// <param name="_">The unused fixture seed.</param>
        /// <returns>The media content fixture.</returns>
        public static MediaContent Create(Random _) => new()
        {
            Media = new Media
            {
                Uri = "http://javaone.com/keynote.mpg", Title = "Javaone Keynote", Width = 640, Height = 480,
                Format = "video/mpg4", Duration = 18_000_000, Size = 58_982_400, Bitrate = 262_144,
                Persons = new List<string> { "Bill Gates", "Steve Jobs" }, Player = MediaPlayer.Java, Copyright = null,
            },
            Images = new List<Image>
            {
                new Image { Uri = "http://javaone.com/keynote_large.jpg", Title = "Javaone Keynote", Width = 1024, Height = 768, Size = ImageSize.Large },
                new Image { Uri = "http://javaone.com/keynote_small.jpg", Title = "Javaone Keynote", Width = 320, Height = 240, Size = ImageSize.Small },
            },
        };
    }

    public enum UserType { Unregistered, Registered, Moderator, DoesNotExist }

    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class BadgeCount
    {
        [Key(0)] public int Gold;
        [Key(1)] public int Silver;
        [Key(2)] public int Bronze;
    }

    /// <summary>The Stack Exchange API's shallow_user, as Jil's benchmark models (and MessagePack-CSharp's) carry it.</summary>
    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class ShallowUser
    {
        [Key(0)] public int? UserId;
        [Key(1)] public string DisplayName;
        [Key(2)] public int? Reputation;
        [Key(3)] public UserType UserType;
        [Key(4)] public string ProfileImage;
        [Key(5)] public string Link;
        [Key(6)] public int? AcceptRate;
        [Key(7)] public BadgeCount BadgeCounts;

        /// <summary>Creates a user for the Q&amp;A fixture.</summary>
        /// <param name="r">The seeded random number generator.</param>
        /// <returns>The generated fixture.</returns>
        public static ShallowUser Create(Random r)
        {
            int id = r.Next(1, 9_000_000);
            return new ShallowUser
            {
                UserId = id, DisplayName = Data.Name(r), Reputation = r.Next(1, 400_000), UserType = UserType.Registered,
                ProfileImage = $"https://i.sstatic.net/{id:x8}.jpg?s=256", Link = $"https://stackoverflow.com/users/{id}",
                AcceptRate = r.Next(3) == 0 ? null : r.Next(40, 100),
                BadgeCounts = new BadgeCount { Gold = r.Next(50), Silver = r.Next(500), Bronze = r.Next(900) },
            };
        }
    }

    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class Comment
    {
        [Key(0)] public int CommentId;
        [Key(1)] public int PostId;
        [Key(2)] public DateTime CreationDate;
        [Key(3)] public int Score;
        [Key(4)] public bool Edited;
        [Key(5)] public string Body;
        [Key(6)] public ShallowUser Owner;
        [Key(7)] public ShallowUser ReplyToUser;
        [Key(8)] public string Link;
    }

    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class Answer
    {
        [Key(0)] public int AnswerId;
        [Key(1)] public int QuestionId;
        [Key(2)] public DateTime CreationDate;
        [Key(3)] public DateTime LastActivityDate;
        [Key(4)] public DateTime? LastEditDate;
        [Key(5)] public int Score;
        [Key(6)] public bool IsAccepted;
        [Key(7)] public string Body;
        [Key(8)] public ShallowUser Owner;
        [Key(9)] public List<Comment> Comments;
        [Key(10)] public int UpVoteCount;
        [Key(11)] public int DownVoteCount;
        [Key(12)] public string Link;
    }

    /// <summary>The Stack Exchange API's question, the fields Jil's benchmark model has that a page of questions fills.</summary>
    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class Question
    {
        [Key(0)] public int QuestionId;
        [Key(1)] public DateTime CreationDate;
        [Key(2)] public DateTime LastActivityDate;
        [Key(3)] public DateTime? LastEditDate;
        [Key(4)] public DateTime? LockedDate;
        [Key(5)] public DateTime? ClosedDate;
        [Key(6)] public string ClosedReason;
        [Key(7)] public int AnswerCount;
        [Key(8)] public int? AcceptedAnswerId;
        [Key(9)] public int? BountyAmount;
        [Key(10)] public DateTime? BountyClosesDate;
        [Key(11)] public string Title;
        [Key(12)] public string Body;
        [Key(13)] public List<string> Tags;
        [Key(14)] public int UpVoteCount;
        [Key(15)] public int DownVoteCount;
        [Key(16)] public int FavoriteCount;
        [Key(17)] public int ViewCount;
        [Key(18)] public int Score;
        [Key(19)] public bool IsAnswered;
        [Key(20)] public ShallowUser Owner;
        [Key(21)] public List<Answer> Answers;
        [Key(22)] public List<Comment> Comments;
        [Key(23)] public string Link;
    }

    /// <summary>
    /// A page of 20 questions with their answers and comments in the Stack Exchange API's wrapper, the models Jil's
    /// benchmark suite brought to .NET and MessagePack-CSharp's and MemoryPack's benchmarks reuse.
    /// </summary>
    [NinoType, LuminPackable]
    [MemoryPackable]
    [MessagePackObject]
    public partial class StackOverflowPage
    {
        [Key(0)] public List<Question> Items;
        [Key(1)] public bool HasMore;
        [Key(2)] public int QuotaMax;
        [Key(3)] public int QuotaRemaining;
        [Key(4)] public int Page;
        [Key(5)] public int PageSize;
        [Key(6)] public int Total;

        private static readonly string[] TagNames = {"c#", ".net", "serialization", "performance", "asp.net-core",
            "unity3d", "protobuf", "json", "messagepack", "generics", "linq", "async-await"};

        /// <summary>Creates comments belonging to a question or an answer.</summary>
        /// <param name="r">The seeded random number generator.</param>
        /// <param name="post">The parent post identifier.</param>
        /// <param name="count">The number of comments to generate.</param>
        /// <returns>The generated comments.</returns>
        private static List<Comment> Comments(Random r, int post, int count) => Enumerable.Range(0, count).Select(_ =>
        {
            int id = r.Next(100_000_000, 140_000_000);
            return new Comment
            {
                CommentId = id, PostId = post, CreationDate = Data.Epoch.AddMinutes(r.Next(200_000)), Score = r.Next(12),
                Edited = r.Next(5) == 0, Body = Data.Html(r, 1), Owner = ShallowUser.Create(r),
                ReplyToUser = r.Next(3) == 0 ? ShallowUser.Create(r) : null,
                Link = $"https://stackoverflow.com/questions/{post}#comment{id}_{post}",
            };
        }).ToList();

        /// <summary>Creates one page of questions and answers.</summary>
        /// <param name="r">The seeded random number generator.</param>
        /// <returns>The generated fixture.</returns>
        public static StackOverflowPage Create(Random r) => new()
        {
            HasMore = true, QuotaMax = 10_000, QuotaRemaining = 9_312, Page = 1, PageSize = 20, Total = 24_118_563,
            Items = Enumerable.Range(0, 20).Select(_ =>
            {
                int id = r.Next(70_000_000, 79_000_000);
                var created = Data.Epoch.AddMinutes(r.Next(500_000));
                var answers = Enumerable.Range(0, r.Next(1, 5)).Select(_ =>
                {
                    int answer = r.Next(70_000_000, 79_000_000);
                    return new Answer
                    {
                        AnswerId = answer, QuestionId = id, CreationDate = created.AddMinutes(r.Next(1, 600)),
                        LastActivityDate = created.AddMinutes(r.Next(600, 6_000)),
                        LastEditDate = r.Next(2) == 0 ? created.AddMinutes(r.Next(600, 6_000)) : null, Score = r.Next(-2, 90),
                        IsAccepted = r.Next(4) == 0, Body = Data.Html(r, r.Next(3, 9)), Owner = ShallowUser.Create(r),
                        Comments = Comments(r, answer, r.Next(1, 4)), UpVoteCount = r.Next(100), DownVoteCount = r.Next(4),
                        Link = $"https://stackoverflow.com/a/{answer}",
                    };
                }).ToList();
                bool closed = r.Next(10) == 0;
                return new Question
                {
                    QuestionId = id, CreationDate = created, LastActivityDate = created.AddMinutes(r.Next(10, 9_000)),
                    LastEditDate = r.Next(2) == 0 ? created.AddMinutes(r.Next(5, 600)) : null, LockedDate = null,
                    ClosedDate = closed ? created.AddDays(1) : null, ClosedReason = closed ? "Duplicate" : null,
                    AnswerCount = answers.Count, AcceptedAnswerId = answers.FirstOrDefault(a => a.IsAccepted)?.AnswerId,
                    BountyAmount = r.Next(8) == 0 ? 50 * r.Next(1, 10) : null, BountyClosesDate = null,
                    Title = "How do I serialize a " + TagNames[r.Next(TagNames.Length)] + " type without allocating?",
                    Body = Data.Html(r, r.Next(4, 12)),
                    Tags = Enumerable.Range(0, r.Next(1, 5)).Select(_ => TagNames[r.Next(TagNames.Length)]).Distinct().ToList(),
                    UpVoteCount = r.Next(200), DownVoteCount = r.Next(10), FavoriteCount = r.Next(40), ViewCount = r.Next(90_000),
                    Score = r.Next(-3, 190), IsAnswered = answers.Count > 0, Owner = ShallowUser.Create(r), Answers = answers,
                    Comments = Comments(r, id, r.Next(1, 4)), Link = $"https://stackoverflow.com/questions/{id}",
                };
            }).ToList(),
        };
    }
}
