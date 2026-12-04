using System.Reflection;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Generators;
using ActualLab.Testing.Collections;
using ActualLab.Tests;
using User = ActualLab.Fusion.Authentication.User;

namespace ActualLab.Fusion.Tests.Serialization;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class SerializationTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void SessionSerialization()
    {
        // act + assert
        default(Session).AssertPassesThroughAllSerializers(Out);
        new Session("0123456789-0123456789").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void UserSerialization()
    {
        // act + assert: a plain user
        var user = new User("b", "bob");
        AssertEqual(user.PassThroughAllSerializers(Out), user);

        // act + assert: a user with claims and identities
        user = new User("b", "bob") { Version = 3 }
            .WithClaim("email1", "bob1@bob.bom")
            .WithClaim("email2", "bob2@bob.bom")
            .WithIdentity("google/1", "s")
            .WithIdentity("google/2", "q");
        AssertEqual(user.PassThroughAllSerializers(Out), user);
    }

#if !NETFRAMEWORK
    [Fact(Skip =
        "Must be executed manually: MemoryPack caches formatters, "
        + "so StringAsSymbolMemoryPackFormatterAttribute.Formatter is accessed just once.")]
    public void OldAndNewUserSerializationCompatibility()
    {
        StringAsSymbolMemoryPackFormatterAttribute.IsEnabled = true;
        try {
            // act + assert: old to new
            var oldUser = new Types.OldUser("b", "bob");
            var newUser = AssertPassesThroughMemoryPack<Types.OldUser, User>(oldUser, AssertEqual);
            newUser.Claims.Count.Should().Be(0);
            newUser.Identities.Count.Should().Be(0);

            oldUser = new Types.OldUser("b", "bob") { Version = 3 }
                .WithClaim("email1", "bob1@bob.bom")
                .WithClaim("email2", "bob2@bob.bom")
                .WithIdentity("google/1", "s")
                .WithIdentity("google/2", "q");
            newUser = AssertPassesThroughMemoryPack<Types.OldUser, User>(oldUser, AssertEqual);
            newUser.Claims.Count.Should().Be(2);
            newUser.Identities.Count.Should().Be(2);

            // act + assert: new to old
            newUser = new User("b", "bob");
            oldUser = AssertPassesThroughMemoryPack<User, Types.OldUser>(newUser, AssertEqual);
            oldUser.Claims.Count.Should().Be(0);
            oldUser.Identities.Count.Should().Be(0);

            newUser = new User("b", "bob") { Version = 3 }
                .WithClaim("email1", "bob1@bob.bom")
                .WithClaim("email2", "bob2@bob.bom")
                .WithIdentity("google/1", "s")
                .WithIdentity("google/2", "q");
            oldUser = AssertPassesThroughMemoryPack<User, Types.OldUser>(newUser, AssertEqual);
            oldUser.Claims.Count.Should().Be(2);
            oldUser.Identities.Count.Should().Be(2);
        }
        finally {
            StringAsSymbolMemoryPackFormatterAttribute.IsEnabled = false;
        }
    }
#endif

    [Fact]
    public void TestCommandSerialization()
    {
        // act
        var c = new Types.TestCommand<HasStringId>("1", new("2")).PassThroughAllSerializers();

        // assert
        c.Id.Should().Be("1");
        c.Value!.Id.Should().Be("2");
    }

    [Fact]
    public void ScreenshotSerialization()
    {
        // arrange
        var s = new Screenshot {
            Width = 10,
            Height = 20,
            CapturedAt = Moment.Now,
            Image = [1, 2, 3],
        };

        // act
        var t = s.PassThroughAllSerializers();

        // assert
        t.Width.Should().Be(s.Width);
        t.Height.Should().Be(s.Height);
        t.CapturedAt.Should().Be(s.CapturedAt);
        t.Image.Should().Equal(s.Image);
    }

    [Fact]
    public void DbUserSerialization()
    {
        // arrange
        var u = new DbUser { Id = 1, Name = "Alice", Email = "alice@test.com" };

        // act
        var t = u.PassThroughAllSerializers(Out);

        // assert
        t.Id.Should().Be(u.Id);
        t.Name.Should().Be(u.Name);
        t.Email.Should().Be(u.Email);
    }

    [Fact]
    public void DbChatSerialization()
    {
        // arrange
        var c = new DbChat {
            Id = 42,
            Title = "Test Chat",
            Author = new DbUser { Id = 1, Name = "Alice", Email = "alice@test.com" },
        };

        // act
        var t = c.PassThroughAllSerializers(Out);

        // assert
        t.Id.Should().Be(c.Id);
        t.Title.Should().Be(c.Title);
        t.Author.Id.Should().Be(c.Author.Id);
        t.Author.Name.Should().Be(c.Author.Name);
    }

    [Fact]
    public void DbMessageSerialization()
    {
        // arrange
        var m = new DbMessage {
            Id = 100,
            Date = new DateTime(2025, 1, 15, 12, 0, 0, DateTimeKind.Utc),
            Text = "Hello, world!",
            Author = new DbUser { Id = 1, Name = "Alice", Email = "alice@test.com" },
            Chat = new DbChat {
                Id = 42,
                Title = "Test Chat",
                Author = new DbUser { Id = 1, Name = "Alice", Email = "alice@test.com" },
            },
        };

        // act
        var t = m.PassThroughAllSerializers(Out);

        // assert
        t.Id.Should().Be(m.Id);
        t.Date.Should().Be(m.Date);
        t.Text.Should().Be(m.Text);
        t.Author.Name.Should().Be(m.Author.Name);
        t.Chat.Title.Should().Be(m.Chat.Title);
    }

    [Fact]
    public void ByteStringSerialization()
    {
        // arrange
        var s = new ByteString([1, 2, 3]);

        // act + assert
        s.AssertPassesThroughAllSerializers();
    }

    [Fact]
    public void SessionAuthInfoSerialization()
    {
        // arrange
        var si = new SessionAuthInfo(new Session(RandomStringGenerator.Default.Next())) {
            UserId = RandomStringGenerator.Default.Next(),
            AuthenticatedIdentity = new UserIdentity("a", "b"),
            IsSignOutForced = true,
        };

        // act + assert
        Test(si);

        void Test(SessionAuthInfo s) {
            var t = s.PassThroughAllSerializers();
            t.SessionHash.Should().Be(s.SessionHash);
            t.UserId.Should().Be(s.UserId);
            t.AuthenticatedIdentity.Should().Be(s.AuthenticatedIdentity);
            t.IsSignOutForced.Should().Be(s.IsSignOutForced);
        }
    }

    [Fact]
    public void SessionInfoSerialization()
    {
        // arrange
        var si = new SessionInfo(new Session(RandomStringGenerator.Default.Next())) {
            Version = 1,
            CreatedAt = Moment.Now,
            LastSeenAt = Moment.Now + TimeSpan.FromSeconds(1),
            UserId = RandomStringGenerator.Default.Next(),
            AuthenticatedIdentity = new UserIdentity("a", "b"),
            IPAddress = "1.1.1.1",
            UserAgent = "None",
            IsSignOutForced = true,
            Options = PropertyBag.Empty
                .KeylessSet((Symbol)"test")
                .KeylessSet(true),
        };

        // act + assert
        si.Options.Count.Should().Be(2);
        Test(si);

        void Test(SessionInfo s) {
            var t = s.PassThroughAllSerializers();
            t.SessionHash.Should().Be(s.SessionHash);
            t.Version.Should().Be(s.Version);
            t.CreatedAt.Should().Be(s.CreatedAt);
            t.LastSeenAt.Should().Be(s.LastSeenAt);
            t.IPAddress.Should().Be(s.IPAddress);
            t.UserAgent.Should().Be(s.UserAgent);
            t.AuthenticatedIdentity.Should().Be(s.AuthenticatedIdentity);
            t.IsSignOutForced.Should().Be(s.IsSignOutForced);
            AssertEqual(s.Options, t.Options);
        }
    }

    [Theory]
#if !NETFRAMEWORK
    [InlineData(typeof(MemoryPackByteSerializer))]
#endif
    [InlineData(typeof(MessagePackByteSerializer))]
    public void ByteSerializerStringSerialization(Type serializerType)
    {
        // arrange
        var serializer = (IByteSerializer)serializerType
            .GetProperty("Default", BindingFlags.Static | BindingFlags.Public)!
            .GetValue(null)!;
        var typedSerializer = serializer.ToTyped<string?>();

        // act
        for (var i = 1; i <= 1000; i++) {
            var s = i < 0 ? null : new string('\0', i);
            var bytes = new ByteString(typedSerializer.Write(s).WrittenMemory);
            // Out.WriteLine(bytes.ToHexString());
            // bytes.Bytes.Span[0].Should().NotBe(0);
        }
    }

    // Private methods

    private T2 AssertPassesThroughMemoryPack<T1, T2>(T1 value, Action<T2, T1> assertion)
    {
#if NETFRAMEWORK
        throw new NotSupportedException("MemoryPack doesn't run on .NET Framework.");
#else
        var serializer = new TestSerializer("MemoryPack", () => MemoryPackByteSerializer.Default);
        var result = serializer.PassThrough<T1, T2>(value, Out);
        assertion.Invoke(result, value);
        return result;
#endif
    }

    private static User ToNewUser(Types.OldUser user)
        => new(user.Id, user.Name, user.Version, user.Claims.ToApiMap(), user.JsonCompatibleIdentities.ToApiMap());

    private static void AssertEqual(PropertyBag a, PropertyBag b)
    {
        b.Count.Should().Be(a.Count);
        foreach (var item in b.Items)
            item.Value.Should().Be(a[item.Key]);
    }

    private static void AssertEqual(User some, User expected)
    {
        some.Id.Should().Be(expected.Id);
        some.Name.Should().Be(expected.Name);
        some.Version.Should().Be(expected.Version);
        some.Claims.Should().BeEquivalentTo(expected.Claims);
        some.Identities.Should().BeEquivalentTo(expected.Identities);
    }

    private static void AssertEqual(User user, Types.OldUser expected)
        => AssertEqual(user, ToNewUser(expected));

    private static void AssertEqual(Types.OldUser user, User expected)
        => AssertEqual(ToNewUser(user), expected);
}
