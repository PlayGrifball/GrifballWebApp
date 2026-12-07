using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A user as an aggregate (#319): made by <see cref="User.Register"/> or <see cref="User.ImportPlaceholder"/>, its own
/// fields changed only by its methods, which refuse the moves no user makes (tied to two Xbox accounts, one Xbox account
/// tied to two users, the import overwriting a chosen region).
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class UserAggregateTests
{
    private const int West = 1;
    private const int Central = 2;

    private static readonly LateLeagueRules Rules = new(KFactor: 32, WinThreshold: 3, BonusPerWin: 10, MaxBonus: 20, LossThreshold: 3, PenaltyPerLoss: 10, MaxPenalty: 20);
    private static readonly int[] expected = new[] { 24, 24, 34, 44, 44 };
    private static readonly int[] ServedDownToNone = [1, 0, 0];
    private static readonly int[] expectedArray = new[] { 20, 20, 30, 40 };
    private static readonly int[] expectedArray0 = new[] { 1, 2 };

    [Test]
    public void Register_IsARealUser_TiedToNothing()
    {
        var user = User.Register("alice", "alice@example.com", "Alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((user.UserName, user.Email, user.DisplayName), Is.EqualTo(("alice", "alice@example.com", "Alice")));
            Assert.That(user.IsDummyUser, Is.False);
            Assert.That(user.IsImportPlaceholder, Is.False);
            Assert.That((user.XboxUserID, user.DiscordUserID, user.RegionID, user.RegionSource), Is.EqualTo(((long?)null, (long?)null, (int?)null, (RegionSource?)null)));
            Assert.That((user.MMR, user.Wins, user.Losses, user.WinStreak, user.LossStreak), Is.EqualTo((User.StartingMMR, 0, 0, 0, 0)));
            Assert.That(user.SecurityStamp, Is.Not.Empty);
            Assert.That(User.Register("bob").DisplayName, Is.Null);
            Assert.Throws<ArgumentException>(() => User.Register(" "), "A user has a user name");
            Assert.Throws<ArgumentException>(() => User.Register("carol", displayName: new string('n', User.DisplayNameMaxLength + 1)), "A display name fits its column");
        }
    }

    private static readonly (string, string)[] BothMains = [("Xbox", "10"), ("Discord", "7")];
    private static readonly (string, string)[] TwoXboxLogins = [("Xbox", "10"), ("Xbox", "30")];

    private static List<(string, string)> LoginsOf(User user) => user.UserLogins.Select(l => (l.LoginProvider, l.ProviderKey)).ToList();

    [Test]
    public void MainAccounts_AreOnesTheUserSignsInWith_TheRule()
    {
        // The columns only say which of a user's logins is the main one: whatever gives a main gives its login
        var user = User.Register("alice");
        user.TieToXbox(10);
        user.LinkDiscord(7);
        var placeholder = User.ImportPlaceholder("historical:Tag:20", "Tag", 20);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoginsOf(user), Is.EquivalentTo(BothMains));
            Assert.That(user.MainAccountsWithoutALogin(), Is.Empty);
            Assert.That(LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "20") }), "Its person signs in with it to take it over");
        }
    }

    [Test]
    public void APlaceholderMadeReal_SignsInWithItsMain_AndARealUsersLoginsStayAsTheyAre()
    {
        var placeholder = User.ImportPlaceholder("historical:Tag:10", "Tag", 10);
        var real = User.Register("alice");

        placeholder.BecomeRealUser();
        placeholder.BecomeRealUser();
        real.BecomeRealUser();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "10") }));
            Assert.That(real.UserLogins, Is.Empty);
        }
    }

    [Test]
    public void TakingOverAPlaceholder_MakesItARealUser_UnderTheNewName_AndRefusesARealUser()
    {
        var placeholder = User.ImportPlaceholder("historical:Tag:10", "Tag", 10);

        placeholder.TakeOver("tag", "TAG");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((placeholder.IsDummyUser, placeholder.UserName, placeholder.NormalizedUserName), Is.EqualTo((false, "tag", "TAG")));
            Assert.That(LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "10") }));
            Assert.Throws<InvalidOperationException>(() => placeholder.TakeOver("again", "AGAIN"));
        }
    }

    [Test]
    public void APlaceholderWithoutOneMainsLogin_GetsOnlyTheLoginOfWhatItIsGiven()
    {
        var placeholder = User.ImportPlaceholder("historical:Tag:10", "Tag", 10, signInTaken: true);

        placeholder.LinkDiscord(7);

        Assert.That(LoginsOf(placeholder), Is.EqualTo(new[] { ("Discord", "7") }), "Someone else signs in with the Xbox account");
    }

    [Test]
    public void APlaceholdersSignIn_IsGivenOnlyFromAPlaceholderToARealAccount()
    {
        var placeholder = User.ImportPlaceholder("historical:Tag:10", "Tag", 10);
        var real = User.Register("alice");
        var login = placeholder.UserLogins.Single();

        placeholder.GiveSignInTo(login, real);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((placeholder.UserLogins.Count, LoginsOf(real).Single()), Is.EqualTo((0, ("Xbox", "10"))));
            Assert.Throws<InvalidOperationException>(() => real.GiveSignInTo(login, User.Register("bob")));
        }
    }

    [Test]
    public void APlaceholderTakingAMain_LeavesAThirdUsersSignInWithThem()
    {
        var from = User.ImportPlaceholder("historical:Tag:10", "Tag", 10, signInTaken: true);
        var third = User.Register("carol");
        third.AddLogin("Xbox", "10");
        var login = third.UserLogins.Single();
        login.UserId = 9;
        var placeholder = User.ImportPlaceholder("historical:Other", "Other", null);

        placeholder.TakeXboxFrom(from, login);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(placeholder.XboxUserID, Is.EqualTo(10));
            Assert.That(placeholder.UserLogins, Is.Empty);
            Assert.That(third.UserLogins, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void AMainThatChanges_GivesItsLogin_AndTheOldLoginStays()
    {
        var user = User.Register("alice");
        user.TieToXbox(10);

        user.UntieXbox();
        user.TieToXbox(30);
        user.AddLogin("Xbox", "30");

        Assert.That(LoginsOf(user), Is.EquivalentTo(TwoXboxLogins), "Each once: they still sign in with the old one");
    }

    [Test]
    public void ALoginIsTaken_NeverFromUnderItsOwnersMain()
    {
        var owner = User.Register("alice");
        owner.TieToXbox(10);
        var other = User.Register("bob");
        var login = owner.UserLogins.Single();

        var refused = Assert.Throws<InvalidOperationException>(() => other.TakeLogin(login, owner));
        var mainBefore = owner.IsMainAccountLogin("Xbox", "10");
        owner.UntieXbox();
        other.TakeLogin(login, owner);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Does.Contain("main account"));
            Assert.That(mainBefore, Is.True);
            Assert.That(owner.UserLogins, Is.Empty);
            Assert.That(other.UserLogins, Is.EqualTo(new[] { login }));
            Assert.That(login.User, Is.SameAs(other));
        }
    }

    [Test]
    public void AMergeTakesAMainWithItsLogin_OrGivesOne()
    {
        var withLogin = User.Register("alice");
        withLogin.TieToXbox(10);
        var without = User.ImportPlaceholder("historical:Tag:30", "Tag", 30);
        var first = User.Register("bob");
        var second = User.Register("carol");
        var login = withLogin.UserLogins.Single();

        first.TakeXboxFrom(withLogin, login);
        second.TakeXboxFrom(without);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.UserLogins, Is.EqualTo(new[] { login }));
            Assert.That(withLogin.UserLogins, Is.Empty);
            Assert.That(LoginsOf(second), Is.EqualTo(new[] { ("Xbox", "30") }));
        }
    }

    [Test]
    public void APlaceholderTakingAMain_TakesItsSignIn()
    {
        var from = User.Register("alice");
        from.TieToXbox(10);
        var placeholder = User.ImportPlaceholder("historical:Tag", "Tag", null);

        placeholder.TakeXboxFrom(from, from.UserLogins.Single());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(placeholder.XboxUserID, Is.EqualTo(10));
            Assert.That(LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "10") }));
        }
    }

    [Test]
    public void ALoginThatIsAMain_CantBeLetGo()
    {
        var user = User.Register("alice");
        user.TieToXbox(10);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.IsMainAccountLogin("Xbox", "10"), Is.True);
            Assert.That(user.IsMainAccountLogin("Xbox", "11"), Is.False);
            Assert.That(user.IsMainAccountLogin("Discord", "10"), Is.False);
        }
    }

    [Test]
    public void ImportPlaceholder_IsADummyUser_ShownByItsGamertag()
    {
        var placeholder = User.ImportPlaceholder("historical:Old Tag", "Old Tag", null);
        var tied = User.ImportPlaceholder("historical:Tag:123", "Tag", 123);
        var longName = User.ImportPlaceholder("historical:" + new string('g', 40), new string('g', 40), null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((placeholder.UserName, placeholder.NormalizedUserName, placeholder.DisplayName), Is.EqualTo(("historical:Old Tag", "HISTORICAL:OLD TAG", "Old Tag")));
            Assert.That(placeholder.IsDummyUser, Is.True);
            Assert.That(placeholder.IsImportPlaceholder, Is.True);
            Assert.That(tied.XboxUserID, Is.EqualTo(123));
            Assert.That(tied.IsImportPlaceholder, Is.False, "Tied to its account, it is that account's user");
            Assert.That(longName.DisplayName, Has.Length.EqualTo(User.DisplayNameMaxLength));
            Assert.Throws<ArgumentException>(() => User.ImportPlaceholder("oldtag", "Old Tag", null), "A placeholder's name has the prefix");
            Assert.Throws<ArgumentException>(() => User.ImportPlaceholder("historical:Old Tag", " ", null), "And a gamertag");
        }
    }

    [Test]
    public void TieToXbox_TiesOnce_AndRefusesASecondAccountOrAHeldOne()
    {
        var user = User.Register("alice");
        var xbox = XboxUser.FromXbox(10, "Alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.TieToXbox(xbox), Is.EqualTo(XboxTie.Tied));
            Assert.That(user.TieToXbox(xbox), Is.EqualTo(XboxTie.AlreadyTied));
            Assert.That(user.TieToXbox(10), Is.EqualTo(XboxTie.AlreadyTied));
            Assert.That((user.XboxUserID, user.XboxUser), Is.EqualTo(((long?)10, xbox)), "The same account again changes nothing");
            Assert.That(user.TieToXbox(20), Is.EqualTo(XboxTie.TiedToOther), "Tied already: untie first");
            Assert.That(user.TieToXbox(XboxUser.FromXbox(20, "Other")), Is.EqualTo(XboxTie.TiedToOther));
            Assert.That((user.XboxUserID, user.XboxUser), Is.EqualTo(((long?)10, xbox)), "Refused, nothing changed");
        }

        var holder = User.Seed(id: 1, xboxUser: XboxUser.FromXbox(30, "Held"));
        var held = holder.XboxUser!;
        // As EF fixes up the inverse of a tracked pair
        typeof(XboxUser).GetProperty(nameof(XboxUser.User))!.SetValue(held, holder);
        var taker = User.Register("taker");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(taker.TieToXbox(held), Is.EqualTo(XboxTie.HeldByOther), "Another user holds it");
            Assert.That((taker.XboxUserID, taker.XboxUser), Is.EqualTo(((long?)null, (XboxUser?)null)), "Refused, nothing changed");
            Assert.That(user.TieToXbox(held), Is.EqualTo(XboxTie.TiedToOther), "Its own account first: untie that first");
            Assert.That(holder.TieToXbox(held), Is.EqualTo(XboxTie.AlreadyTied), "The holder itself");
        }

        holder.UntieXbox();
        Assert.That(taker.TieToXbox(held), Is.EqualTo(XboxTie.Tied));
        using (Assert.EnterMultipleScope())
        {
            Assert.That((holder.XboxUserID, holder.XboxUser), Is.EqualTo(((long?)null, (XboxUser?)null)));
            Assert.That(taker.XboxUserID, Is.EqualTo(30), "Untied from its holder, it may be taken");
        }

        user.UntieXbox();
        user.UntieXbox();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.TieToXbox(20), Is.EqualTo(XboxTie.Tied));
            Assert.That(user.XboxUserID, Is.EqualTo(20), "Untied, the user may be tied to another");
        }
    }

    [Test]
    public void ADummyUser_BecomesARealOne_AndBack()
    {
        var placeholder = User.ImportPlaceholder("historical:Old Tag", "Old Tag", null);

        placeholder.BecomeRealUser();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(placeholder.IsDummyUser, Is.False);
            Assert.That(placeholder.IsImportPlaceholder, Is.False, "A real user is no placeholder");
        }

        placeholder.BecomeDummy();
        Assert.That(placeholder.IsDummyUser, Is.True);
    }

    [Test]
    public void Rename_KeepsADisplayNameToItsColumn()
    {
        var user = User.Register("alice", displayName: "Alice");

        user.Rename("Ally");
        Assert.That(user.DisplayName, Is.EqualTo("Ally"));
        user.Rename(null);
        Assert.That(user.DisplayName, Is.Null);
        Assert.Throws<ArgumentException>(() => user.Rename(new string('n', User.DisplayNameMaxLength + 1)));
        Assert.That(user.DisplayName, Is.Null, "Refused: nothing changed");
    }

    [Test]
    public void LinkDiscord_LinksOnce_AndRefusesASecondAccount()
    {
        var user = User.Register("alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.LinkDiscord(5), Is.EqualTo(DiscordLinking.Linked));
            Assert.That(user.LinkDiscord(5), Is.EqualTo(DiscordLinking.AlreadyLinked));
            Assert.That(user.LinkDiscord(6), Is.EqualTo(DiscordLinking.LinkedToOther));
            Assert.That(user.DiscordUserID, Is.EqualTo(5), "Refused: still the first");
        }

        var account = DiscordUser.FromDiscord(6, "alice");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.LinkDiscord(account), Is.EqualTo(DiscordLinking.LinkedToOther));
            Assert.That(user.DiscordUser, Is.Null, "Refused: the navigation stays too");
        }

        user.UnlinkDiscord();
        Assert.That(user.DiscordUserID, Is.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.LinkDiscord(account), Is.EqualTo(DiscordLinking.Linked));
            Assert.That((user.DiscordUserID, user.DiscordUser), Is.EqualTo(((long?)6, account)));
            Assert.That(user.ShownName(), Is.EqualTo("alice"), "Its Discord name is the name shown");
        }
    }

    [Test]
    public void ChooseRegion_ByTheUserOrASysadmin_SetsItWithWhoChose()
    {
        var user = User.Register("alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.ChooseRegion(West, RegionSource.User), Is.EqualTo(RegionChoice.Set));
            Assert.That((user.RegionID, user.RegionSource), Is.EqualTo(((int?)West, (RegionSource?)RegionSource.User)));
            Assert.That(user.ChooseRegion(West, RegionSource.User), Is.EqualTo(RegionChoice.Unchanged));
            Assert.That(user.ChooseRegion(West, RegionSource.Sysadmin), Is.EqualTo(RegionChoice.Set), "The same region, now a sysadmin's");
            Assert.That(user.RegionSource, Is.EqualTo(RegionSource.Sysadmin));
            Assert.That(user.ChooseRegion(null, RegionSource.Sysadmin), Is.EqualTo(RegionChoice.Set));
            Assert.That((user.RegionID, user.RegionSource), Is.EqualTo(((int?)null, (RegionSource?)null)), "Cleared: nobody's choice");
            Assert.That(user.ChooseRegion(null, RegionSource.User), Is.EqualTo(RegionChoice.Unchanged));
            Assert.Throws<ArgumentOutOfRangeException>(() => user.ChooseRegion(West, (RegionSource)9));
        }
    }

    [Test]
    public void ChooseProfilePicture_StartsAsTheEmblem_AndTakesTheOneChosen()
    {
        var user = User.Register("alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.ProfilePicture, Is.EqualTo(ProfilePictureChoice.Spartan));
            Assert.That(user.ChooseProfilePicture(ProfilePictureChoice.Spartan), Is.False, "Already so");
            Assert.That(user.ChooseProfilePicture(ProfilePictureChoice.GamerPicture), Is.True);
            Assert.That(user.ProfilePicture, Is.EqualTo(ProfilePictureChoice.GamerPicture));
            Assert.Throws<ArgumentOutOfRangeException>(() => user.ChooseProfilePicture((ProfilePictureChoice)9));
        }
    }

    [Test]
    public void ChooseTheme_StartsWithNone_TakesOneChosen_AndRefusesOneTooLongForItsColumn()
    {
        var user = User.Register("alice");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.Theme, Is.Null);
            Assert.That(user.ChooseTheme(null), Is.False, "Already so");
            Assert.That(user.ChooseTheme("{}"), Is.True);
            Assert.That(user.Theme, Is.EqualTo("{}"));
            Assert.That(user.ChooseTheme("{}"), Is.False, "Already so");
            Assert.That(user.ChooseTheme(null), Is.True);
            Assert.That(user.Theme, Is.Null);
            Assert.Throws<ArgumentOutOfRangeException>(() => user.ChooseTheme(new string('x', User.ThemeMaxLength + 1)));
        }
    }

    [Test]
    public void ChooseRegion_ByTheImport_FillsOnlyWhatNoOneChose()
    {
        var empty = User.Register("empty");
        var chosen = User.Register("chosen");
        chosen.ChooseRegion(West, RegionSource.User);
        var admin = User.Register("admin");
        admin.ChooseRegion(West, RegionSource.Sysadmin);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(empty.ChooseRegion(null, RegionSource.Import), Is.EqualTo(RegionChoice.Unchanged), "No region to fill in");
            Assert.That(empty.ChooseRegion(West, RegionSource.Import), Is.EqualTo(RegionChoice.Set));
            Assert.That((empty.RegionID, empty.RegionSource), Is.EqualTo(((int?)West, (RegionSource?)RegionSource.Import)));
            Assert.That(empty.ChooseRegion(West, RegionSource.Import), Is.EqualTo(RegionChoice.Unchanged));
            Assert.That(empty.ChooseRegion(Central, RegionSource.Import), Is.EqualTo(RegionChoice.Set), "The import's own region, updated");
            Assert.That(empty.ChooseRegion(null, RegionSource.Import), Is.EqualTo(RegionChoice.Unchanged), "Never cleared by the import");
            Assert.That(empty.RegionID, Is.EqualTo(Central));

            Assert.That(chosen.ChooseRegion(Central, RegionSource.Import), Is.EqualTo(RegionChoice.KeptChosen));
            Assert.That(admin.ChooseRegion(Central, RegionSource.Import), Is.EqualTo(RegionChoice.KeptChosen));
            Assert.That((chosen.RegionID, admin.RegionID), Is.EqualTo(((int?)West, (int?)West)), "The user's and the sysadmin's choices stay");
            Assert.That(empty.ChooseRegion(West, RegionSource.User), Is.EqualTo(RegionChoice.Set), "A person's choice is over the import's");
        }
    }

    [Test]
    public void RecordLateLeagueWin_GrowsTheStreak_AndItsBonusUpToTheCap()
    {
        var user = User.Register("alice");
        user.SeedLateLeagueRecord(losses: 2, lossStreak: 2);

        var gains = Enumerable.Range(0, 5).Select(_ => user.RecordLateLeagueWin(Rules)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(gains, Is.EqualTo(expected), "From the third win in a row +10 a win, up to +20");
            Assert.That((user.Wins, user.Losses, user.WinStreak, user.LossStreak), Is.EqualTo((5, 2, 5, 0)), "A win ends the loss streak");
            Assert.That(user.MMR, Is.EqualTo(User.StartingMMR + gains.Sum()));
        }
    }

    [Test]
    public void RecordLateLeagueLoss_GrowsTheStreak_AndNeverTakesTheMmrBelowZero()
    {
        var user = User.Register("alice");
        user.SeedLateLeagueRecord(wins: 1, winStreak: 1);

        var losses = Enumerable.Range(0, 4).Select(_ => user.RecordLateLeagueLoss(Rules)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(losses, Is.EqualTo(expectedArray), "From the third loss in a row -10 a loss, up to -20");
            Assert.That((user.Wins, user.Losses, user.WinStreak, user.LossStreak), Is.EqualTo((1, 4, 0, 4)), "A loss ends the win streak");
            Assert.That(user.MMR, Is.EqualTo(User.StartingMMR - 110));
        }

        user.SeedLateLeagueRecord(mmr: 15);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.RecordLateLeagueLoss(Rules), Is.EqualTo(15), "Only what it had");
            Assert.That(user.MMR, Is.Zero);
        }
        Assert.Throws<ArgumentNullException>(() => user.RecordLateLeagueLoss(null!));
        Assert.Throws<ArgumentNullException>(() => user.RecordLateLeagueWin(null!));
    }

    [Test]
    public void SetLowPriority_RaisesTheKindOfChange_EvenForAPlayerWithNoMmrToForfeit()
    {
        var user = User.Seed(userName: "alice", id: 7);
        user.SeedLateLeagueRecord(mmr: 0);
        ((IHasDomainEvents)user).ClearDomainEvents();

        user.SetLowPriority(3, Rules);
        user.SetLowPriority(5, Rules);
        user.SetLowPriority(0, Rules);

        Assert.That(((IHasDomainEvents)user).DomainEvents.OfType<LowPriorityChanged>().Select(e => (e.Games, e.MmrForfeited, e.Kind)), Is.EqualTo(new[]
        {
            (3, 0, LowPriorityChangeKind.Given), (5, 0, LowPriorityChangeKind.Changed), (0, 0, LowPriorityChangeKind.Lifted),
        }));
    }

    [Test]
    public void SetLowPriority_FromNone_ForfeitsALoss_AndChangingItForfeitsNoMore()
    {
        var user = User.Register("alice");
        user.SeedLateLeagueRecord(wins: 1, winStreak: 1);

        var given = user.SetLowPriority(3, Rules);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((given.Result, given.MmrForfeited), Is.EqualTo((LowPriorityResult.Given, 20)), "A loss, as one played");
            // Kept, so the MMR's history has it: no game or staff adjustment records it
            Assert.That((given.MmrChange!.Reason, given.MmrChange.MmrBefore, given.MmrChange.MmrAfter), Is.EqualTo((MmrChangeReason.LowPriorityForfeit, User.StartingMMR, User.StartingMMR - 20)));
            Assert.That(user.LowPriorityGames, Is.EqualTo(3));
            Assert.That((user.Wins, user.Losses, user.WinStreak, user.LossStreak), Is.EqualTo((1, 1, 0, 1)));
            Assert.That(user.MMR, Is.EqualTo(User.StartingMMR - 20));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.SetLowPriority(5, Rules), Is.EqualTo(new LowPriorityChange(LowPriorityResult.Changed, 0)), "Already on it: no second forfeit");
            Assert.That(user.SetLowPriority(5, Rules), Is.EqualTo(new LowPriorityChange(LowPriorityResult.Unchanged, 0)));
            Assert.That(user.Losses, Is.EqualTo(1));
            Assert.That(user.SetLowPriority(0, Rules), Is.EqualTo(new LowPriorityChange(LowPriorityResult.Lifted, 0)));
            Assert.That(user.LowPriorityGames, Is.Zero);
            Assert.That(user.SetLowPriority(0, Rules), Is.EqualTo(new LowPriorityChange(LowPriorityResult.Unchanged, 0)), "Nothing to lift");
        }

        var again = user.SetLowPriority(2, Rules);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(again.Result, Is.EqualTo(LowPriorityResult.Given), "Lifted, then given again: a new penalty");
            Assert.That(user.Losses, Is.EqualTo(2));
            Assert.That(() => user.SetLowPriority(-1, Rules), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => user.SetLowPriority(User.MaxLowPriorityGames + 1, Rules), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => user.SetLowPriority(1, null!), Throws.ArgumentNullException);
        }
    }

    [Test]
    public void LateLeagueGames_ServeTheLowPriority_DownToNone()
    {
        var user = User.Register("alice");
        user.SetLowPriority(2, Rules);

        var left = new List<int>();
        user.RecordLateLeagueWin(Rules);
        left.Add(user.LowPriorityGames);
        user.RecordLateLeagueLoss(Rules);
        left.Add(user.LowPriorityGames);
        user.RecordLateLeagueWin(Rules);
        left.Add(user.LowPriorityGames);

        Assert.That(left, Is.EqualTo(ServedDownToNone), "A game played, won or lost, is one served; never below none");
    }

    [Test]
    public void ServingAGame_AndAMergeBringingALongerOne_TellThePages()
    {
        var player = User.Seed(userName: "alice", id: 7);
        player.SetLowPriority(2, Rules);
        ((IHasDomainEvents)player).ClearDomainEvents();
        player.RecordLateLeagueWin(Rules);
        var served = ((IHasDomainEvents)player).DomainEvents.OfType<LowPriorityChanged>().ToList();

        var to = User.Seed(userName: "to", id: 8);
        var from = User.Seed(userName: "from", id: 9);
        from.SetLowPriority(4, Rules);
        ((IHasDomainEvents)to).ClearDomainEvents();
        to.TakeLateLeagueRecordFrom(from);
        var merged = ((IHasDomainEvents)to).DomainEvents.OfType<LowPriorityChanged>().ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(served.Select(e => (e.Games, e.MmrForfeited, e.Kind)), Is.EqualTo(new[] { (1, 0, LowPriorityChangeKind.Served) }), "A game served: one fewer left");
            Assert.That(merged.Select(e => (e.Games, e.MmrForfeited, e.Kind)), Is.EqualTo(new[] { (4, 0, LowPriorityChangeKind.Merged) }), "The merge brought the longer one");
        }
    }

    [Test]
    public void TakeLateLeagueRecordFrom_KeepsTheLongerLowPriority()
    {
        var to = User.Register("to");
        to.SetLowPriority(2, Rules);
        var from = User.Register("from");
        from.SetLowPriority(4, Rules);

        to.TakeLateLeagueRecordFrom(from);

        Assert.That((to.LowPriorityGames, from.LowPriorityGames), Is.EqualTo((4, 0)), "One person: the penalty they still owe");
    }

    [Test]
    public void TakeLateLeagueRecordFrom_WeighsTheMmrByGames_AndLeavesTheSourceWithNone()
    {
        var to = User.Register("to");
        to.SeedLateLeagueRecord(wins: 3, losses: 1, mmr: 1100, winStreak: 2);
        var from = User.Register("from");
        from.SeedLateLeagueRecord(wins: 1, losses: 3, mmr: 900, lossStreak: 3);

        var record = to.TakeLateLeagueRecordFrom(from);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((to.MMR, to.Wins, to.Losses, to.WinStreak, to.LossStreak), Is.EqualTo((1000, 4, 4, 2, 0)), "Its own streak, having played");
            Assert.That((record!.Reason, record.MmrBefore, record.MmrAfter), Is.EqualTo((MmrChangeReason.Merge, 1100, 1000)), "Kept for the MMR's history");
            Assert.That((from.Wins, from.Losses, from.WinStreak, from.LossStreak), Is.EqualTo((0, 0, 0, 0)));
        }

        var fresh = User.Register("fresh");
        var veteran = User.Register("veteran");
        veteran.SeedLateLeagueRecord(wins: 2, mmr: 1200, winStreak: 2);
        fresh.TakeLateLeagueRecordFrom(veteran);
        var none = User.Register("none");
        var fromNone = fresh.TakeLateLeagueRecordFrom(none);
        var fromItself = fresh.TakeLateLeagueRecordFrom(fresh);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((fresh.MMR, fresh.Wins, fresh.WinStreak), Is.EqualTo((1200, 2, 2)), "Having played none, the source's streak; nothing from no games or itself");
            Assert.That((fromNone, fromItself), Is.EqualTo(((MmrChange?)null, (MmrChange?)null)), "No MMR moved, nothing to keep");
            var same = User.Register("same");
            same.SeedLateLeagueRecord(wins: 1, mmr: 1200);
            Assert.That(fresh.TakeLateLeagueRecordFrom(same), Is.Null, "Weighed to the MMR it had: nothing to keep");
        }
    }

    [Test]
    public void TakeXboxAndDiscordFrom_MoveTheSourcesAccounts()
    {
        var to = User.Seed(id: 1, xboxUserID: 10, discordUserID: 5);
        var from = User.Seed(id: 2, xboxUserID: 20, discordUserID: 6);

        to.TakeXboxFrom(from);
        to.TakeDiscordFrom(from);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((to.XboxUserID, to.DiscordUserID), Is.EqualTo(((long?)20, (long?)6)), "The source's accounts, in place of its own");
            Assert.That((from.XboxUserID, from.DiscordUserID), Is.EqualTo(((long?)null, (long?)null)));
        }

        to.TakeXboxFrom(from);
        to.TakeDiscordFrom(from);
        to.TakeXboxFrom(to);
        to.TakeDiscordFrom(to);
        Assert.That((to.XboxUserID, to.DiscordUserID), Is.EqualTo(((long?)20, (long?)6)), "A source with none, or itself, changes nothing");
    }

    [Test]
    public void TakeExperiencesFrom_GivesTheVersionsItLacked_AndEmptiesTheSource()
    {
        var to = User.Register("to");
        var from = User.Register("from");
        to.TakeExperiencesFrom(to);
        to.SeedExperience(1);
        from.SeedExperience(1);
        from.SeedExperience(2);

        to.TakeExperiencesFrom(from);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(to.PersonExperiences.Select(e => e.GameVersionID), Is.EquivalentTo(expectedArray0), "Each version once");
            Assert.That(from.PersonExperiences, Is.Empty);
        }
    }
}
