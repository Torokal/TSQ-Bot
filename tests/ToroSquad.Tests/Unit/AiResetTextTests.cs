using System.Globalization;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// The fixed phrase rules, times, plan names, conditions and post links of the reset notices. Every sentence here is made up
/// in the manner of the real announcements.
/// </summary>
public sealed class AiResetTextTests
{
    private static readonly System.Text.Json.JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault };

    private static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    [Theory]
    // done
    [InlineData("We have reset everyone's limits.", ResetWording.Completed)]
    [InlineData("Limits have been reset for all plans. A second one comes next week.", ResetWording.Completed)]
    [InlineData("The reset has fully propagated.", ResetWording.Completed)]
    [InlineData("Reset all propagated.", ResetWording.Completed)]
    [InlineData("Fixed the outage, then reset weekly limits.", ResetWording.Completed)]
    [InlineData("You're back to 100%.", ResetWording.Completed)]
    // mostly, rolling
    [InlineData("The reset has mostly propagated. We will reset again tomorrow.", ResetWording.Mostly)]
    [InlineData("We're resetting limits for everyone.", ResetWording.Rolling)]
    [InlineData("We are reseting limits, should land within the hour.", ResetWording.Rolling)]
    [InlineData("Giving everyone a banked reset.", ResetWording.Rolling)]
    // future
    [InlineData("We will reset limits later today.", ResetWording.Pending)]
    [InlineData("Tomorrow, we reset the limits.", ResetWording.Pending)]
    [InlineData("The reset will be done tomorrow.", ResetWording.Pending)]
    [InlineData("We're resetting limits on Friday.", ResetWording.Pending)]
    [InlineData("Apologies, rate limit reset incoming.", ResetWording.Pending)]
    // called off
    [InlineData("The reset is cancelled.", ResetWording.Withdrawn)]
    [InlineData("We have to postpone tomorrow's reset.", ResetWording.Withdrawn)]
    [InlineData("We won't be resetting limits after all.", ResetWording.Withdrawn)]
    // proves nothing
    [InlineData("", ResetWording.Unclear)]
    [InlineData("We might reset limits this week.", ResetWording.Unclear)]
    [InlineData("We're thinking about resetting limits.", ResetWording.Unclear)]
    [InlineData("Once the limits are reset, we will tell you.", ResetWording.Unclear)]
    [InlineData("We have not reset anything yet.", ResetWording.Unclear)]
    [InlineData("The outage is over and the fix is done.", ResetWording.Unclear)]
    [InlineData("Scheduled maintenance is done.", ResetWording.Unclear)]
    [InlineData("You can buy an extra reset in settings.", ResetWording.Unclear)]
    [InlineData("A new model is available today.", ResetWording.Unclear)]
    public void The_wording_proves_no_more_than_it_says(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    // A promise or a later time turns every "done" and "happening now" phrase into a plan.
    [InlineData("We will ship a fix and reset limits tomorrow.")]
    [InlineData("We'll roll out the fix tonight and reset usage limits for everyone.")]
    [InlineData("We're going to fix this and reset weekly limits.")]
    [InlineData("We plan to celebrate by resetting limits this weekend.")]
    [InlineData("Everyone will be back to 100% in an hour.")]
    [InlineData("Limits reset for everyone tomorrow.")]
    [InlineData("Training is done. We will reset limits tomorrow to celebrate.")]
    [InlineData("The second reset should land tomorrow by 4pm PST. Enjoy the holidays.")]
    [InlineData("The next reset should land on Monday.")]
    [InlineData("We're resetting everyone's limits at 5pm PT today.")]
    [InlineData("We're resetting limits tonight.")]
    [InlineData("We're resetting limits this weekend.")]
    [InlineData("Resetting usage limits for all paid plans in a few hours.")]
    [InlineData("Resetting everyone's Gemini quota on December 28.")]
    [InlineData("Tomorrow we are resetting limits for all paid users.")]
    [InlineData("We are resetting limits as soon as the fix lands.")]
    [InlineData("We're about to reset limits.")]
    [InlineData("We're resetting limits soon.")]
    public void What_is_only_announced_is_never_read_as_done_or_under_way(string text) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(ResetWording.Pending);

    [Theory]
    // What a reset leaves out, or that it was late, does not call it off.
    [InlineData("Reset 5-hour limits for all users; weekly limits won't be reset.", ResetWording.Completed)]
    [InlineData("We have reset 5-hour limits for everyone. Weekly limits will not be reset.", ResetWording.Completed)]
    [InlineData("We have reset limits for all users. This will not reset your weekly schedule.", ResetWording.Completed)]
    [InlineData("Apologies for the delayed reset. It's done.", ResetWording.Completed)]
    [InlineData("Sorry for the delayed reset, all propagated now.", ResetWording.Completed)]
    [InlineData("Yesterday's reset was delayed, but it has now propagated to everyone.", ResetWording.Completed)]
    [InlineData("We had to postpone the launch, so we have reset limits for everyone.", ResetWording.Completed)]
    [InlineData("Reset landed. No reset tomorrow though, enjoy the weekend.", ResetWording.Completed)]
    [InlineData("We're resetting limits now. We won't reset them again this week.", ResetWording.Rolling)]
    // Really called off, or not now.
    [InlineData("The reset has been called off.", ResetWording.Withdrawn)]
    [InlineData("Tomorrow's reset is postponed.", ResetWording.Withdrawn)]
    [InlineData("We're not resetting limits today.", ResetWording.Withdrawn)]
    [InlineData("No reset today, sorry.", ResetWording.Withdrawn)]
    // Denied: proves nothing.
    [InlineData("We decided against resetting limits.", ResetWording.Unclear)]
    [InlineData("We have no plans of resetting limits.", ResetWording.Unclear)]
    [InlineData("The reset hasn't propagated yet.", ResetWording.Unclear)]
    [InlineData("Limits will feel fresh once we've reset them.", ResetWording.Unclear)]
    [InlineData("Weekly limits won't be reset.", ResetWording.Unclear)]
    [InlineData("On Friday we reset limits for everyone.", ResetWording.Unclear)] // last or next Friday
    // A later time that is not about the reset, or a promise about something after it, changes nothing.
    [InlineData("We have reset limits. The next model comes tomorrow.", ResetWording.Completed)]
    [InlineData("We have reset limits for everyone, happy Friday!", ResetWording.Completed)]
    [InlineData("We have reset limits because of Monday's outage.", ResetWording.Completed)]
    [InlineData("We're resetting limits for everyone. Happy Friday!", ResetWording.Rolling)]
    [InlineData("We're resetting limits, should land in the next 30 minutes.", ResetWording.Rolling)]
    [InlineData("We're resetting limits once again.", ResetWording.Rolling)]
    [InlineData("It's done. We'll reset again next week.", ResetWording.Completed)]
    [InlineData("Shipped the fix and reset limits for everyone.", ResetWording.Completed)]
    public void Denials_delays_and_side_remarks_are_told_apart_from_the_reset_itself(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("GPT-6.4 has landed in Codex. We will reset usage limits tomorrow to celebrate.", ResetWording.Pending)]
    [InlineData("Astra has landed. Tomorrow we reset everyone's limits so you can try it.", ResetWording.Pending)]
    [InlineData("Astra has landed. We will reset limits again tomorrow.", ResetWording.Pending)]
    [InlineData("GPT-6.4 has landed with higher limits. We will reset usage tomorrow.", ResetWording.Pending)]
    [InlineData("The fix has propagated to all regions. We will reset everyone's limits later today.", ResetWording.Pending)]
    [InlineData("The fix is propagating in all regions. We will reset limits tomorrow.", ResetWording.Pending)]
    [InlineData("The migration is mostly done. We will reset everyone's limits tomorrow.", ResetWording.Pending)]
    [InlineData("Codex is back to 100%. We'll reset limits tomorrow as an apology.", ResetWording.Pending)]
    [InlineData("We did it again, 30 million weekly users! Reset coming tomorrow.", ResetWording.Pending)]
    [InlineData("Astra has landed. Reset tomorrow!", ResetWording.Pending)]
    [InlineData("The fix has landed.", ResetWording.Unclear)]
    // the reset itself, whatever is promised next
    [InlineData("The new model has landed and we have reset usage limits for everyone.", ResetWording.Completed)]
    [InlineData("The reset for Plus and Pro users has landed.", ResetWording.Completed)]
    [InlineData("It has propagated to all accounts.", ResetWording.Completed)]
    [InlineData("All propagated. Dots will come to the web tomorrow.", ResetWording.Completed)]
    [InlineData("Back to 100%. We will reset again tomorrow.", ResetWording.Completed)]
    [InlineData("All propagated. The rest will be live tomorrow.", ResetWording.Completed)]
    [InlineData("Mostly propagated. It will be fully done within the hour.", ResetWording.Mostly)]
    [InlineData("Mostly propagated. The remaining accounts will be reset within the hour.", ResetWording.Mostly)]
    public void What_landed_must_be_the_reset_and_not_something_else(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("After a rough morning, we have reset usage limits for everyone.", ResetWording.Completed)]
    [InlineData("Once again, we have reset everyone's Codex limits.", ResetWording.Completed)]
    [InlineData("If you hit your limits this morning, good news, we have reset them for everyone.", ResetWording.Completed)]
    [InlineData("After investigating the reports, we've reset usage for all paid plans.", ResetWording.Completed)]
    [InlineData("You may have noticed already: we have reset your Codex usage limits.", ResetWording.Completed)]
    [InlineData("No need to wait until tomorrow, limits have been reset for everyone.", ResetWording.Completed)]
    [InlineData("After the outage we have reset limits for all users.", ResetWording.Completed)]
    // conditions
    [InlineData("We will tell you after we have reset limits.", ResetWording.Unclear)]
    [InlineData("If we have reset your limits, you will see it in settings.", ResetWording.Unclear)]
    [InlineData("Once we have reset the limits, you will be back to 100%.", ResetWording.Unclear)]
    [InlineData("Once everyone's 5-hour limits have been reset, we will tell you.", ResetWording.Unclear)]
    [InlineData("If the limits on your account have been reset, you will see it in settings.", ResetWording.Unclear)]
    [InlineData("Once the fix is out and we have reset limits, we will write a post-mortem.", ResetWording.Unclear)]
    [InlineData("You can start again when your limits have been reset.", ResetWording.Unclear)]
    [InlineData("Once the reset is complete, we will tell you.", ResetWording.Unclear)]
    public void We_have_reset_is_a_fact_unless_the_condition_is_about_it(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We're resetting limits Friday. Plan your threads.", ResetWording.Pending)]
    [InlineData("We're resetting limits Monday morning.", ResetWording.Pending)]
    [InlineData("We're resetting limits at midnight PT.", ResetWording.Pending)]
    [InlineData("We're resetting limits at noon.", ResetWording.Pending)]
    [InlineData("We're resetting limits at 17:00 UTC.", ResetWording.Pending)]
    [InlineData("We're resetting limits after the holidays.", ResetWording.Pending)]
    [InlineData("We're resetting limits in two hours.", ResetWording.Pending)]
    [InlineData("We're resetting limits on New Year's Eve.", ResetWording.Pending)]
    [InlineData("We're resetting limits on the 28th.", ResetWording.Pending)]
    [InlineData("We're resetting limits on 28 December.", ResetWording.Pending)]
    [InlineData("We're resetting limits 12/28.", ResetWording.Pending)]
    [InlineData("We're resetting limits by end of day.", ResetWording.Pending)]
    [InlineData("We're celebrating 30M users by resetting everyone's limits at 5pm PT today.", ResetWording.Pending)]
    [InlineData("Making up for it by resetting all usage limits on December 28.", ResetWording.Pending)]
    [InlineData("Limits reset for everyone on Christmas.", ResetWording.Pending)]
    [InlineData("GPT-6.4 is here. Limits get reset on Friday.", ResetWording.Pending)]
    [InlineData("We're giving everyone a banked reset. It will be added tomorrow.", ResetWording.Pending)]
    [InlineData("We're giving everyone a reset. It will land on Friday.", ResetWording.Pending)]
    // a remark about a day is not the day of the reset
    [InlineData("We're resetting limits for everyone, enjoy your Friday!", ResetWording.Rolling)]
    [InlineData("We're resetting limits for everyone because of Monday's outage.", ResetWording.Rolling)]
    [InlineData("We're resetting limits after the weekend outage.", ResetWording.Rolling)]
    [InlineData("We're resetting limits for everyone after a rough start in the morning.", ResetWording.Rolling)]
    [InlineData("Resetting limits for everyone. It will be done later today.", ResetWording.Rolling)]
    [InlineData("We're giving everyone a banked reset. Enjoy your weekend.", ResetWording.Rolling)]
    [InlineData("Followed up by resetting usage limits for everyone on December 20.", ResetWording.Completed)]
    [InlineData("Reset landed, see you tomorrow for more news.", ResetWording.Completed)]
    [InlineData("All propagated, have fun tomorrow!", ResetWording.Completed)]
    [InlineData("The reset has landed — big day tomorrow.", ResetWording.Completed)]
    [InlineData("The fix has landed, we'll reset limits tomorrow.", ResetWording.Pending)]
    [InlineData("The fix has landed, tomorrow everyone gets a reset.", ResetWording.Pending)]
    [InlineData("Limits reset for everyone, starting tomorrow.", ResetWording.Pending)]
    [InlineData("All propagated, second one tomorrow.", ResetWording.Pending)]
    public void A_reset_that_is_said_to_happen_at_a_later_time_has_not_begun(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    /// <summary>The same in short form, and "a usage reset", which is a thing to come and not "usage was reset".</summary>
    [Theory]
    [InlineData("New day, new usage reset for paid users of Codex. Lands tomorrow morning.", ResetWording.Pending)]
    [InlineData("New day, new usage reset for paid users of Codex. Lands by end of day.", ResetWording.Pending)]
    [InlineData("We're preparing a usage reset for all paid users. Will keep you posted.", ResetWording.Unclear)]
    [InlineData("30M! Usage reset for all paid users incoming.", ResetWording.Unclear)]
    [InlineData("Codex is back to 100%. Reset at 5pm PT.", ResetWording.Pending)]
    [InlineData("We did it again! 40M weekly users. A reset is on its way.", ResetWording.Pending)]
    [InlineData("40M weekly users. Reset to follow.", ResetWording.Pending)]
    [InlineData("The limit reset is in 2 hours.", ResetWording.Pending)]
    [InlineData("Resetting everyone's limits 5pm PT today.", ResetWording.Pending)]
    [InlineData("We're resetting everyone's limits at the end of the day.", ResetWording.Pending)]
    [InlineData("Resetting everyone's Gemini quota on Antigravity starting December 28.", ResetWording.Pending)]
    [InlineData("Limits reset for everyone on Monday at 9am PT.", ResetWording.Pending)]
    [InlineData("We're resetting limits with the launch Friday.", ResetWording.Pending)]
    [InlineData("To mark the end of the week, we're resetting everyone's Gemini quota on Antigravity!", ResetWording.Rolling)]
    [InlineData("We had an outage this afternoon and are resetting everyone's limits.", ResetWording.Rolling)]
    [InlineData("That's the third reset in 5 days! All propagated. Enjoy.", ResetWording.Completed)]
    [InlineData("Limits reset for everyone who hit the bug on Monday.", ResetWording.Completed)]
    [InlineData("We're resetting limits for everyone because of the outage that started at 9am PT.", ResetWording.Rolling)]
    [InlineData("We're giving everyone a banked reset, valid until December 28.", ResetWording.Rolling)]
    [InlineData("Limits have been reset for everyone. Use your banked reset by December 28.", ResetWording.Completed)]
    [InlineData("Resetting limits for everyone after the planned downtime on Friday.", ResetWording.Pending)]
    public void A_time_in_short_form_is_a_time_to_come_unless_it_belongs_to_something_else(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    /// <summary>A denial, a doubt or a wish about something else does not hide the reset stated next to it — and proves none.</summary>
    [Theory]
    [InlineData("We want to make sure everyone can build over the weekend, so we're resetting everyone's Gemini quota on Antigravity!", ResetWording.Rolling)]
    [InlineData("You may have noticed slower responses today, so we're resetting usage limits for all paid users.", ResetWording.Rolling)]
    [InlineData("The fix hasn't fully landed yet, so we're resetting everyone's limits in the meantime.", ResetWording.Rolling)]
    [InlineData("Fixed a caching bug that may have used more limits than intended, then reset limits for all users.", ResetWording.Completed)]
    [InlineData("Fixed a bug where weekly limits weren't reset on time and reset limits for all users.", ResetWording.Completed)]
    [InlineData("Should we celebrate and reset everyone's limits?", ResetWording.Unclear)]
    [InlineData("The team might ship a fix tonight and reset limits.", ResetWording.Unclear)]
    [InlineData("Said it may extend the promotion and reset weekly limits at the end.", ResetWording.Unclear)]
    [InlineData("We hope to fix this soon, and we're resetting limits if it takes longer.", ResetWording.Unclear)]
    [InlineData("Once we know what happened, we might fix it, so resetting limits is not needed.", ResetWording.Unclear)]
    [InlineData("If the fix doesn't hold, we're considering our options and we're resetting limits.", ResetWording.Unclear)]
    public void A_doubt_about_something_else_neither_hides_nor_proves_the_reset(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("Sorry, the reset was delayed by an hour. It's rolling out now.", ResetWording.Rolling)]
    [InlineData("The reset was delayed by an hour. It is live now for everyone.", ResetWording.Rolling)]
    [InlineData("Reset delayed a bit by the outage. Propagating now, enjoy.", ResetWording.Rolling)]
    [InlineData("The reset was delayed by an hour, but it's rolling out now.", ResetWording.Rolling)]
    [InlineData("Reset was delayed but is now rolling out.", ResetWording.Rolling)]
    [InlineData("We moved the reset to Friday. It's out of our hands.", ResetWording.Withdrawn)]
    [InlineData("The reset was postponed until GPT-6.4 ships. It's rolling out now to Plus users.", ResetWording.Withdrawn)]
    [InlineData("Reset postponed. Rolling out the fix first.", ResetWording.Withdrawn)]
    [InlineData("The reset is delayed because of an outage. We found the fix. It's rolling out now.", ResetWording.Withdrawn)]
    [InlineData("The reset is cancelled. The new model is rolling out now.", ResetWording.Withdrawn)]
    public void A_late_reset_that_is_under_way_is_not_called_off(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We're working to fix this and reset usage limits for everyone.", ResetWording.Pending)]
    [InlineData("Goal is to ship the fix today and reset usage limits right after.", ResetWording.Pending)]
    [InlineData("Give us an hour to ship the fix and reset limits.", ResetWording.Pending)]
    [InlineData("We expect to have limits reset for everyone this afternoon.", ResetWording.Pending)]
    [InlineData("One banked reset, usable until January 10, will be added to your account soon.", ResetWording.Pending)]
    [InlineData("If we hit 30M users this week, limits reset for everyone.", ResetWording.Unclear)]
    [InlineData("If this post gets 10k likes we're resetting everyone's limits.", ResetWording.Unclear)]
    [InlineData("We fixed the usage meter without resetting limits.", ResetWording.Unclear)]
    [InlineData("Rather than resetting limits we refunded the usage.", ResetWording.Unclear)]
    [InlineData("We're looking into resetting limits for people who were affected.", ResetWording.Unclear)]
    [InlineData("The reset did not go through for anyone, we're on it.", ResetWording.Unclear)]
    // true ones that share the words
    [InlineData("It took us two hours to fix the bug and reset usage limits for everyone.", ResetWording.Completed)]
    [InlineData("We need to do better, so we fixed the bug and reset limits for everyone.", ResetWording.Completed)]
    [InlineData("We hit 30M users this week, limits reset for everyone.", ResetWording.Completed)]
    [InlineData("If you were affected, good news, we're resetting everyone's limits.", ResetWording.Rolling)]
    [InlineData("We're resetting 5-hour limits without resetting weekly ones.", ResetWording.Rolling)]
    [InlineData("Instead of an apology, we're resetting limits for everyone.", ResetWording.Rolling)]
    public void An_intention_an_idea_or_a_denial_is_not_a_reset(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("Reset pushed to all accounts. Enjoy!", ResetWording.Completed)]
    [InlineData("Just pushed the reset to everyone.", ResetWording.Completed)]
    [InlineData("The reset has been pushed out to every account.", ResetWording.Completed)]
    [InlineData("The delayed reset is live for everyone now.", ResetWording.Completed)]
    [InlineData("The delayed reset is rolling out now, thanks for waiting.", ResetWording.Rolling)]
    [InlineData("Pushed the reset button. Everyone's usage is fresh.", ResetWording.Rolling)]
    [InlineData("Reset pushed. Enjoy.", ResetWording.Unclear)]
    [InlineData("We need to push the reset to tomorrow.", ResetWording.Withdrawn)]
    [InlineData("The reset is pushed back a few hours.", ResetWording.Withdrawn)]
    [InlineData("Reset has been pushed to 5pm PT.", ResetWording.Withdrawn)]
    [InlineData("We delayed the reset, sorry.", ResetWording.Withdrawn)]
    [InlineData("The reset will not happen today.", ResetWording.Withdrawn)]
    [InlineData("We're holding off on the reset until the systems are stable.", ResetWording.Withdrawn)]
    [InlineData("Tomorrow's reset is off.", ResetWording.Withdrawn)]
    [InlineData("We had to roll back the reset. Limits are where they were before.", ResetWording.Withdrawn)]
    [InlineData("We've rescheduled today's reset to tomorrow at 4pm PT.", ResetWording.Withdrawn)]
    [InlineData("The reset slipped to tomorrow 4pm PT, sorry.", ResetWording.Withdrawn)]
    [InlineData("Reset will now land tomorrow at 4pm PT instead of today.", ResetWording.Withdrawn)]
    [InlineData("The reset is off to a good start.", ResetWording.Unclear)]
    [InlineData("The reset will not come with weekly limits.", ResetWording.Unclear)]
    [InlineData("We rolled back the optimization and have reset limits for everyone.", ResetWording.Completed)]
    public void Pushed_delayed_and_moved_are_told_apart(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("The reset has propagated to most accounts. The rest will follow within the hour.", ResetWording.Mostly)]
    [InlineData("We have reset limits for most users, the remaining accounts follow in the next hours.", ResetWording.Mostly)]
    [InlineData("Reset landed for about 90% of accounts, still working on the rest.", ResetWording.Mostly)]
    [InlineData("Nearly all accounts have been reset, the last ones finish tonight.", ResetWording.Mostly)]
    [InlineData("The reset has propagated to about half of all accounts so far.", ResetWording.Rolling)]
    [InlineData("Reset landed for about 20% of accounts so far.", ResetWording.Rolling)]
    [InlineData("We have reset limits for the 15% of users affected by the bug.", ResetWording.Completed)]
    [InlineData("The bug hit most users, so we have reset limits for everyone.", ResetWording.Completed)]
    [InlineData("We have reset limits for users on most plans.", ResetWording.Completed)]
    public void A_reset_of_some_accounts_is_not_one_of_all(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We reset usage limits for all paid users this morning.", ResetWording.Completed)]
    [InlineData("Usage limits have been fully reset for all paid users.", ResetWording.Completed)]
    [InlineData("Reset complete.", ResetWording.Completed)]
    [InlineData("After the incident was resolved, weekly limits were reset for all users.", ResetWording.Completed)]
    [InlineData("Reset usage limits for all users.", ResetWording.Completed)]
    [InlineData("Quotas reset for everyone on Antigravity!", ResetWording.Completed)]
    [InlineData("We have credited one banked reset to all Plus and Pro accounts.", ResetWording.Completed)]
    [InlineData("Two banked resets have been added to your account.", ResetWording.Completed)]
    [InlineData("On Friday we reset limits for everyone.", ResetWording.Unclear)]
    [InlineData("When we hit 30M we reset limits for everyone.", ResetWording.Unclear)]
    [InlineData("At 5pm PT we reset limits for everyone.", ResetWording.Unclear)]
    [InlineData("Weekly limits are reset every seven days.", ResetWording.Unclear)]
    [InlineData("If your limits were reset twice, that is fine.", ResetWording.Unclear)]
    public void Plain_past_forms_are_known_and_habits_are_not_taken_for_them(string text, ResetWording expected) =>
        ResetText.Read(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We will reset usage limits on December 28.", true)]
    [InlineData("We will reset limits this weekend.", true)]
    [InlineData("We will reset limits tonight.", true)]
    [InlineData("We're resetting limits at 5pm PT.", true)]
    [InlineData("We will reset limits in a bit.", false)]
    [InlineData("Limits will be reset in the next hour.", false)]
    [InlineData("We have reset limits. See you tomorrow.", false)]
    public void A_reset_for_another_day_or_hour_is_recognized(string text, bool expected) =>
        ResetText.NamesLaterDay(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We have reset everyone's limits. We will also credit one additional reset into your bank tomorrow.", ResetWording.Pending)]
    [InlineData("Limits have been reset and we will credit one additional reset into your bank over the next 24 hours.", ResetWording.Pending)]
    [InlineData("We have reset limits and added one reset into your bank.", ResetWording.Completed)]
    [InlineData("We have reset limits and are adding one reset into your bank.", ResetWording.Rolling)]
    [InlineData("We have reset limits. One more into your bank!", ResetWording.Unclear)]
    [InlineData("We have reset limits for everyone and added a banked reset to your account.", ResetWording.Completed)]
    [InlineData("Reset limits for all users, and gave Pro and Max users a banked reset on top.", ResetWording.Completed)]
    [InlineData("We have reset limits for everyone and will give Pro users a banked reset next week.", ResetWording.Pending)]
    public void The_banked_reset_of_a_mixed_announcement_has_its_own_stage(string text, ResetWording expected) =>
        ResetText.ReadBank(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We have added a banked reset to everyone's account.", true)]
    [InlineData("Everyone gets a free banked reset today.", true)]
    [InlineData("The banked reset is online.", true)]
    [InlineData("We have reset limits. Your banked resets stay.", false)]
    [InlineData("Gave all Max users two banked resets.", true)]
    [InlineData("Anyone who was granted a banked reset keeps it.", false)]
    [InlineData("Some users had stacked up to three banked resets already.", false)]
    public void A_text_that_hands_out_a_banked_reset_is_recognized(string text, bool expected) =>
        ResetText.GivesBankedReset(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("We have reset limits for Plus, Pro and Business users.", new[] { NoticeAudience.Plus, NoticeAudience.Pro, NoticeAudience.Business })]
    [InlineData("We're resetting limits across all plus & pro subscriptions.", new[] { NoticeAudience.Plus, NoticeAudience.Pro })]
    [InlineData("Everyone who used one in the affected window is getting another one.", new[] { NoticeAudience.Affected })]
    [InlineData("We have added a banked reset to 500k users.", new[] { NoticeAudience.Other })]
    [InlineData("We have reset everyone's limits.", new NoticeAudience[0])]
    [InlineData("A new plan for Pro users is here. We have reset limits.", new NoticeAudience[0])]
    [InlineData("Thanks to our Plus and Pro users for the patience, we have reset limits for everyone.", new NoticeAudience[0])]
    [InlineData("The bug drained limits for about 5% of Plus and Pro users, and we have reset usage for everyone.", new NoticeAudience[0])]
    [InlineData("The outage affected users in Europe the most, so we have reset limits for everyone.", new NoticeAudience[0])]
    [InlineData("We have reset usage limits for all paid plans except Enterprise.", new[] { NoticeAudience.Paid, NoticeAudience.Other })]
    [InlineData("We have reset limits for everyone on Plus and Pro plans.", new[] { NoticeAudience.Plus, NoticeAudience.Pro })]
    [InlineData("We have reset limits for everyone who was affected.", new[] { NoticeAudience.Affected })]
    [InlineData("Apologies to everyone affected, we have reset everyone's usage limits.", new NoticeAudience[0])]
    [InlineData("Astra is now available to all Plus users and we have reset everyone's usage limits to celebrate.", new NoticeAudience[0])]
    [InlineData("Neon is now available for Ultra subscribers, and we're resetting everyone's Gemini quota on Antigravity.", new NoticeAudience[0])]
    [InlineData("We have reset everyone's usage limits today for all Plus and Pro users.", new[] { NoticeAudience.Plus, NoticeAudience.Pro })]
    [InlineData("We have reset everyone's weekly limits again on Plus and Pro plans.", new[] { NoticeAudience.Plus, NoticeAudience.Pro })]
    [InlineData("We have reset everyone's usage limits for the affected accounts.", new[] { NoticeAudience.Affected })]
    public void Whom_a_reset_is_for_is_read_from_the_clause_that_speaks_of_it(string text, NoticeAudience[] expected) =>
        ResetRows.Audience(ResetText.Recipients(ResetText.Normalize(text))).Should().Equal(expected.Order());

    [Theory]
    [InlineData("We might reset limits this week.", true)]
    [InlineData("We have not reset anything yet.", true)]
    [InlineData("You can buy an extra reset in settings.", true)]
    [InlineData("We might reset again soon. We have reset everyone's limits.", false)]
    [InlineData("Enjoy your fresh usage.", false)]
    public void A_text_that_only_considers_a_reset_is_recognized(string text, bool expected) =>
        ResetText.OnlyConsiders(ResetText.Normalize(text)).Should().Be(expected);

    [Fact]
    public void Typographic_quotes_line_breaks_and_case_do_not_matter_and_an_endless_text_is_cut()
    {
        ResetText.Read(ResetText.Normalize("We’VE  RESET\n everyone’s limits")).Should().Be(ResetWording.Completed);
        ResetText.Normalize(new string('a', 100_000)).Length.Should().Be(ResetText.MaxLength);
        ResetText.Normalize(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("before December 21 at 10am PT", "2026-12-21T18:00:00")] // winter time
    [InlineData("until May 4 at 11:59 pm PDT", "2027-05-05T06:59:00")]   // summer time, the closest year
    [InlineData("until Jan 3rd, at 4pm PT", "2027-01-04T00:00:00")]
    [InlineData("until October 22, 2026 at 12am PT", "2026-10-22T07:00:00")]
    public void A_pacific_time_is_converted_with_its_daylight_saving(string text, string expected) =>
        ResetText.PacificTime(ResetText.Normalize(text), Utc("2026-12-21T19:45:00")).Should().Be(Utc(expected));

    [Theory]
    [InlineData("until December 24")]
    [InlineData("until the end of the month")]
    [InlineData("until February 30 at 9am PT")]
    [InlineData("until March 14, 2027 at 2:30am PT")] // skipped by the change to summer time
    [InlineData("until December 24 at 25pm PT")]
    [InlineData("until 24.12. 9:00")]
    public void A_time_that_is_not_exact_is_not_guessed(string text) =>
        ResetText.PacificTime(ResetText.Normalize(text), Utc("2026-12-21T19:45:00")).Should().BeNull();

    [Theory]
    [InlineData("Limits are raised to 2x through January 3 at 4pm PT.", "2×")]
    [InlineData("We extended the 50% higher limits until Aug 1 at 9am PT.", "50%")]
    [InlineData("Limits are raised to 2x.", null)]
    [InlineData("We made a permanent 20% raise, raised until January 3 at 4pm PT.", null)]
    [InlineData("We have reset limits.", null)]
    [InlineData("The 2x promotion we extended until January 3 at 4pm PT has ended early.", null)]
    [InlineData("Raised limits of 2x kick in on Friday and run until January 9 at 4pm PT.", null)]
    [InlineData("We have not raised limits 2x until January 9 at 4pm PT, that screenshot is fake.", null)]
    [InlineData("Extended the 40% discount on Max until January 9 at 4pm PT.", null)]
    [InlineData("We've extended fast mode, 1.5x faster, until January 9 at 4pm PT.", null)]
    public void Only_a_temporary_increase_with_an_end_is_a_boost(string text, string? factor) =>
        (ResetText.Boost(ResetText.Normalize(text), Utc("2026-12-21T19:45:00"))?.Factor).Should().Be(factor);

    [Theory]
    [InlineData("We are resetting Gemini quotas.", "Gemini")]
    [InlineData("We are resetting everyone's Gemini and Argon quotas.", "Gemini,Argon")]
    [InlineData("We have reset limits for gpt-5-codex.", "GPT-5-Codex")]
    [InlineData("We have reset limits for claude-everything-9.", "")]
    [InlineData("We've reset Gemini and Neon quotas.", "Gemini,Neon")]
    [InlineData("Reset weekly Fable limits for all users.", "Fable")]
    [InlineData("We have reset limits for all users. We're also lowering the limits for gpt-5.6-codex next week.", "")]
    public void Only_models_of_a_fixed_form_are_named(string text, string expected) =>
        string.Join(',', ResetText.Models(ResetText.Normalize(text))).Should().Be(expected);

    [Theory]
    [InlineData("We're resetting everyone's Gemini 3.8 Flash quota.", true)]
    [InlineData("We have reset limits for GPT-5.6 Sol only.", true)]
    [InlineData("We have reset limits for the new Opus model.", true)]
    [InlineData("We're resetting everyone's Gemini quotas.", false)] // named
    [InlineData("We shipped Fable 5.1 and reset everyone's weekly limits.", false)] // the occasion
    [InlineData("We have reset limits for the Opus launch.", false)]
    [InlineData("We have reset everyone's limits.", false)]
    [InlineData("Reset everyone's weekly limit on Fable 5.2.", true)]
    [InlineData("We have reset limits for all users. We're also lowering the limits for gpt-5.6-codex next week.", false)]
    public void A_reset_of_models_that_cannot_be_named_is_not_passed_off_as_one_of_everything(string text, bool expected) =>
        ResetText.LimitsToOtherModels(ResetText.Normalize(text)).Should().Be(expected);

    [Theory]
    [InlineData("Raised Max 20x weekly limits by 50% until January 3 at 4pm PT.", "50%", false)]
    [InlineData("Raised usage up to 2x until January 3 at 4 p.m. PT.", "2×", true)]
    [InlineData("Raised usage 2x until January 3 at 4 p.m. PT.", "2×", false)]
    [InlineData("Raised weekly limits to 150% of normal until January 3 at 4pm PT.", null, false)]
    [InlineData("We're raising limits 2x from January 5 until January 10 at 4pm PT.", null, false)]
    [InlineData("We will be raising limits 2x until January 10 at 4pm PT.", null, false)]
    public void The_size_of_an_increase_is_not_taken_from_a_plan_name_a_total_or_the_future(string text, string? factor, bool upTo)
    {
        var boost = ResetText.Boost(ResetText.Normalize(text), Utc("2026-12-21T19:45:00"));
        (boost?.Factor).Should().Be(factor);
        (boost is null).Should().Be(factor is null);
        if (boost is null)
            return;
        boost.UpTo.Should().Be(upTo);
        boost.Until.Should().Be(Utc("2027-01-04T00:00:00"));
    }

    [Theory]
    [InlineData("All users", new[] { NoticeAudience.Everyone })]
    [InlineData("Pro, Max, Team", new[] { NoticeAudience.Pro, NoticeAudience.Max, NoticeAudience.Team })]
    [InlineData("Pro + standard Team seats", new[] { NoticeAudience.Pro, NoticeAudience.TeamStandard })]
    [InlineData("Max, Ultra + premium seats on Team and legacy seat-based Enterprise", new[] { NoticeAudience.Max, NoticeAudience.Ultra, NoticeAudience.TeamPremium, NoticeAudience.EnterpriseSeats })]
    [InlineData("Everyone on Pro in Atlantis", new[] { NoticeAudience.Pro, NoticeAudience.Other })]
    [InlineData("All paid plans except Enterprise", new[] { NoticeAudience.Paid, NoticeAudience.Other })]
    [InlineData("All plans except Free", new[] { NoticeAudience.Other })]
    [InlineData("All non-Free plans", new[] { NoticeAudience.Other })]
    [InlineData("Not stated in the available post", new NoticeAudience[0])]
    [InlineData("Most accounts", new NoticeAudience[0])]
    [InlineData(null, new NoticeAudience[0])]
    public void Plans_are_read_in_fixed_words_and_an_unknown_one_is_marked_as_unknown(string? scope, NoticeAudience[] expected) =>
        ResetRows.Audience(scope).Should().Equal(expected.Order());

    [Fact]
    public void Conditions_are_read_in_fixed_words_and_an_unknown_one_points_to_the_announcement()
    {
        ResetRows.Conditions(["One reset.", "Apply it in Settings > Usage.", "HIPAA-enabled organizations are excluded.", "Only on a full moon."], Utc("2026-12-21T19:45:00"))
            .Select(c => c.Term).Should().Equal(NoticeTerm.OneUse, NoticeTerm.HipaaExcluded, NoticeTerm.Other);
        ResetRows.Conditions(["For plans that started before December 21 at 10am PT."], Utc("2026-12-21T19:45:00")).Should().Equal(new NoticeCondition(NoticeTerm.SubscribedBefore, Utc("2026-12-21T18:00:00")));
        ResetRows.Conditions(["For plans that started before the holidays."], Utc("2026-12-21T19:45:00")).Should().Equal(new NoticeCondition(NoticeTerm.Other));
    }

    [Theory]
    [InlineData("2134413765903069224", "2026-12-19T22:21:11")]
    [InlineData("2097174560412246215", "2026-09-08T04:05:53")]
    public void A_post_id_carries_the_time_of_the_post(string id, string expected) =>
        XPost.TimeOf(id).Should().BeCloseTo(Utc(expected), TimeSpan.FromSeconds(1));

    [Theory]
    [InlineData("https://x.com/OpenAI/status/2134413765903069224", true)]
    [InlineData("https://twitter.com/openai/status/2134413765903069224?s=20", true)]
    [InlineData("https://mobile.twitter.com/openai/status/2134413765903069224/photo/1", true)]
    [InlineData("https://x.com/openai/status/2134413765903069224#a", true)]
    [InlineData("http://x.com/openai/status/2134413765903069224", false)]
    [InlineData("https://x.com/openai/statuses/2134413765903069224", false)]
    [InlineData("https://x.com/i/web/status/2134413765903069224", false)]
    [InlineData("https://notx.com/openai/status/2134413765903069224", false)]
    [InlineData("https://x.com/openai/status/21344137659030692240000", false)]
    [InlineData("https://x.com/openai/status/99", false)]
    [InlineData(null, false)]
    public void Post_links_are_read_in_their_usual_spellings_only(string? url, bool readable)
    {
        XPost.TryParse(url, out var account, out var id).Should().Be(readable);
        if (!readable)
            return;
        id.Should().Be("2134413765903069224");
        account.Should().BeEquivalentTo("openai");
        ResetProducts.Codex.Accept(account).Should().Be("OpenAI", "an account is written in its own spelling");
    }

    [Fact]
    public void Only_the_one_spelling_tsq_writes_is_canonical()
    {
        string[] accounts = ["OpenAI"];
        XPost.IsCanonical("https://x.com/OpenAI/status/2134413765903069224", accounts).Should().BeTrue();
        foreach (var other in new[] { "https://x.com/openai/status/2134413765903069224", "https://twitter.com/OpenAI/status/2134413765903069224", "https://x.com/OpenAI/status/2134413765903069224?x=1", "https://x.com/Other/status/2134413765903069224" })
            XPost.IsCanonical(other, accounts).Should().BeFalse(other);
    }

    [Theory]
    [InlineData("2026-12-25T07:59:00Z", true)]
    [InlineData("2026-12-25T07:59:00.123Z", true)]
    [InlineData("2026-12-25T07:59Z", true)]
    [InlineData("2026-12-25T10:59:00+03:00", true)]
    [InlineData("2026-12-25T07:59:00", false)] // whose time?
    [InlineData("2026-12-25", false)]
    [InlineData("25/12/2026 07:59:00", false)]
    [InlineData("1970-01-01T00:00:00Z", false)]
    [InlineData("tomorrow at nine o'clock", false)]
    public void A_time_without_an_offset_is_unreadable_not_guessed(string value, bool readable)
    {
        ResetRows.TryTime(value, out var at).Should().Be(readable);
        if (readable)
            at.Should().BeCloseTo(Utc("2026-12-25T07:59:00"), TimeSpan.FromSeconds(1));
    }

    /// <summary>The largest notice a row can lead to still fits the column it is stored in.</summary>
    [Fact]
    public void The_largest_possible_notice_fits_its_column()
    {
        var now = Utc("2026-12-21T19:45:00");
        var account = ResetProducts.Claude.Accounts.MaxBy(a => a.Length)!;
        string Id(int n) => AiResetServer.PostId(now.AddMinutes(-n), n);
        var conditions = new[] { "One reset, across all models and limits.", "By paid tenure: one reset under 6 months, two at 6–12, three over 12.", "HIPAA-enabled organizations are excluded.", "For plans that started before December 21 at 10am PT.", "Other." };
        var deadlines = Enumerable.Range(1, 4).Select(i => new CatalogDeadline("Pro, Max, Ultra, Team, premium seats on Team, standard Team seats, seat-based Enterprise, Enterprise, Business, Edu, Free, Plus, affected, eligible, xyz", $"2027-01-0{i}T07:59:00Z", conditions)).ToList();
        var catalog = ResetRows.FromCatalog(new CatalogRow("observed-" + Id(1), "2026-12-21T19:44:00Z", "reset", "banked", "We have put a reset into your bank.", AiResetServer.PostUrl(account, Id(1)), "curated", deadlines[0].Scope, "fable", null, [], deadlines),
            ResetProducts.Claude, false, now, out _)!;
        var tracker = ResetRows.FromTracker(new TrackerRow("banked", AiResetServer.PostUrl(account, Id(1)), Enumerable.Range(1, 12).Select(i => AiResetServer.PostUrl(account, Id(i))).ToList(), "2026-12-21T19:44:30Z", deadlines[0].Scope, true), ResetProducts.Claude, now, out _)!;
        var plan = new ResetPlan { Post = Id(30), Account = account, Posts = Enumerable.Range(30, 16).Select(Id).Order().ToList(), Target = now };
        var memo = new ResetMemo { Tracker = tracker, Catalog = catalog, Plan = plan, Posts = Enumerable.Range(1, ResetMemo.MaxPosts).Select(Id).ToList(), LinkPost = Id(1), LinkAccount = account };
        var reading = ResetNotices.Read(ResetProducts.Claude, new ResetEvent(Id(1), memo, null), "reset-tracker.com", "claude-resets.com", now);
        reading.Notice.Offers.Should().HaveCount(4).And.OnlyContain(o => o.Conditions.Count == 5 || o.Conditions.Count == 6);
        var json = ToroSquad.Modules.Updates.Application.UpdateNoticeJson.Serialize(reading.Notice with { Memo = System.Text.Json.JsonSerializer.Serialize(memo, Compact) });
        json.Should().NotBeNull("a notice that does not fit would never be announced");
        ToroSquad.Modules.Updates.Application.UpdateNoticeJson.Parse(json)!.Fingerprint.Should().Be(reading.Notice.Fingerprint);
    }
}
