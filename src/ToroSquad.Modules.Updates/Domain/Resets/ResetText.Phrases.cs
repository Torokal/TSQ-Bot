using System.Text.RegularExpressions;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>The phrases <see cref="ResetText"/> knows, for text that is already normalized (lower case, straight quotes).</summary>
public static partial class ResetText
{
    private const string Resetting = @"rese(?:t)?ting";
    private const string Weekday = "(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)";
    private const string Month = "(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)";
    private const string Family = @"(?:[\w.-]*(?:gemini|argon|neon|carbon|hydrogen|gpt-?\d|fable|opus|sonnet|haiku)[\w.-]*|flash|mini|spark|sol|luna|astra)";

    private const string Adverbs = @"(?: now| just| also| already| finally| all| fully| officially| once again)*";
    private const string Condition = @"(?:once(?! again| more)|when|after|until|till|unless|if|whether|as soon as)";
    private const string UnderWay = @"(?:\b(?:we're|we are|i'm|i am)\b|^\w+ing\b)";

    // ---- Where a text is split ----

    private static readonly Regex Sentence = R(@"(?<=[.!?…]) ");

    /// <summary>What is read on its own: a sentence, or the part of one before and after ";" and ", but".</summary>
    /// <remarks>A farewell after a comma or dash is one too: "reset landed, see you tomorrow".</remarks>
    private static readonly Regex Clause = R(
        @"(?<=[.!?…;]) |, but |(?:, | [–—-] )(?=(?:and |so |now )?(?:see (?:you|ya)|have (?:fun|a )|enjoy|more|big|happy|back|sleep|talk)\b)");

    private static readonly Regex Part = R(@"(?<=[.!?…;]) |, | and | but ");
    private static readonly Regex Spaces = R(@"\s+");
    private static readonly Regex DottedHalfDay = R(@"\b([ap])\.m\.");

    // ---- Times that have not come ----

    /// <summary>A day or an hour to come, next to something that is said to be happening.</summary>
    private const string Appointment =
        @"(?:at (?:midnight|noon|\d{1,2}:\d{2})|(?:on|by) the \d{1,2}(?:st|nd|rd|th)|(?:on|by) \d{1,2}(?:st|nd|rd|th)? " + Month + @"[a-z]*|" +
        @"first thing|by (?:the )?(?:end of (?:the )?(?:day|week)|eod|eow)|(?:on|after|over) (?:christmas|new year)|" +
        @"in (?:one|two|three|four|five|six|twelve|\d+) (?:hours?|hrs?|days?)|tmrw)";

    /// <summary>Such a time only when it stands right behind the reset: "resetting limits Friday", not "resetting limits, enjoy your Friday".</summary>
    private const string BareAppointment =
        @"(?:" + Resetting + @"|(?<!\b(?:use|apply|redeem|claim|spend) (?:[\w'-]+ ){0,3})\breset)\b(?:(?!\b(?:because|after|since|following|from|last|past|due|happy|fine|good|your|until|through|before|between|expir(?:es?|ing)|usable|valid|as of|hit|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|\d+(?:st|nd|rd|th) reset)\b)[^,.!?…–—])*? " +
        @"(?:" + Weekday + @"(?: (?:morning|afternoon|evening|night))?|(?:over|after) the (?:weekend|holidays|break)|in the morning|\d{1,2}/\d{1,2}|midnight|noon|" +
        @"(?:this|later this) afternoon|at (?:the )?end of (?:the )?(?:day|week)|\d{1,2}(?::\d{2})? ?(?:am|pm)|" + Month + @"[a-z]*\.? \d{1,2}(?:st|nd|rd|th)?)" +
        @"(?=$|[,.!?…]| (?:pt|pst|pdt|et|utc|today|at|by|for|to|so|and|[–—-])(?: |$|[,.!?…]))";

    private static readonly Regex Dated = R(BareAppointment);

    /// <summary>A time that has not come, wherever in the clause it stands.</summary>
    private static readonly Regex LaterTime = R(
        @"\b(?:tomorrow|tonight|this (?:weekend|evening)|next (?:week|month|" + Weekday + @")|later(?: today| this week)?|in (?:an?|a few|a couple of|\d+) (?:hours?|days?))\b|" +
        @"^(?:on |this )?" + Weekday + @",? we\b|" + Resetting + @"\b[^.!?…]*\b(?:on|by|this) " + Weekday + @"\b|\b(?:land|propagate|live) (?:on |by |this )?" + Weekday + @"\b");

    /// <summary>
    /// A time or condition the rollout is said to wait for. Only for what is said to be happening: a past "reset … at 9am PT" or
    /// "once X was ready" is over.
    /// </summary>
    private static readonly Regex Appointed = R(
        BareAppointment + @"|\b(?:" + Appointment + @"|at \d{1,2}(?::\d{2})? ?(?:am|pm)|(?:on|by) " + Month + @"[a-z]*\.? \d{1,2}|as soon as|once(?! again| more)|" +
        @"when (?:the|this|that|it|our) [^.!?…]*\b(?:lands?|ships?|is (?:out|live|ready|back|done|fixed)))\b|" + Resetting + @"\b[^.!?…]*\bsoon\b");

    /// <summary>When the trouble was that the reset makes up for ("the outage that started at 9am"): not the time of the reset.</summary>
    private static readonly Regex PastOccasion = R(
        @"\b((?:outages?|incidents?|issues?|bugs?|errors?|downtime|slowdowns?|disruptions?|problems?)(?: (?:that|which))? (?:happened|started|began|hit|occurred)(?: \w+)?) " +
        @"(?:on|at|around|since) (?:" + Weekday + @"|" + Month + @"[a-z]*\.? \d{1,2}|\d{1,2}(?::\d{2})? ?(?:am|pm)|\d{1,2}:\d{2})\b");

    /// <summary>Another day, or a named hour: what is announced for it has not begun with the announcement.</summary>
    private static readonly Regex LaterDay = R(
        BareAppointment + @"|\b(?:" + Appointment + @"|tomorrow|tonight|this (?:weekend|evening)|next (?:week|month)|later (?:today|this week)|in (?:a few|a couple of|\d+) (?:hours|days)|" +
        @"(?:on|next) " + Weekday + @"|(?:on|by) " + Month + @"[a-z]*\.? \d{1,2}|at \d{1,2}(?::\d{2})? ?(?:am|pm))\b");

    // ---- How far a reset has come ----

    private static readonly Regex[] Mostly = All(@"\bmostly (?:propagated|done|landed)\b");

    private static readonly Regex[] Delivering = All(
        @"\bshould (?:propagate|land|see it|be showing)\b",
        @"\bpropagating in\b",
        @"\b(?:lands|landing) in the next\b",
        @"\blanding a (?:usage )?reset\b",
        @"\bresets? (?:is|are) (?:now |already )?(?:rolling|going) out\b",
        @"\bpushing (?:the|today's|this) reset (?:out|to (?:all|every))");

    /// <summary>"We have reset …": says so even in a clause that also names what comes next.</summary>
    /// <remarks>"After a rough morning, we have reset …" is a fact; "once we have reset …" and "when limits have been reset" are conditions.</remarks>
    private static readonly Regex[] DoneExplicitly = All(
        @"(?<!\b" + Condition + @"(?:[^:;–—]* and)? )\b(?:we|i)(?:'ve| have)" + Adverbs + @" reset\b(?! incoming)",
        @"(?<!\b(?:will|'ll|to|should|would|could|might|may|must|not|never) |n't )(?<!\b" + Condition + @"\b[^,:;–—]*)" +
        @"(?:\b(?:have|has)|'ve)" + Adverbs + @"(?: been)?" + Adverbs + @" reset\b(?! incoming)",
        @"\bgone ahead and reset\b");

    private static readonly Regex[] Done = All(
        @"(?<!\b(?:will|'ll|to|should|would|could|might|may|must|can|don't|let's) )\b(?:just|also)(?: now| just| also)?(?: been)? reset\b(?! incoming)",
        @"\breset(?:s)?(?: has been| have been)?(?: all)? propagated\b",
        @"\ball propagated\b",
        @"\b(?:has|have)(?: now| already| finally| fully| since)* (?:propagated|landed)\b",
        @"\b(?:reset|confirmed) landed\b",
        @"\breset (?:has been |was |is )?pushed (?:out )?to (?:all|every|your)",
        @"\bpushed (?:the|today's|this) reset (?:out )?to (?:all|every|your)",
        @"\bresets? (?:is|are) (?:now )?live\b",
        @"\ball reset\b",
        @"\bback to 100%",
        @"\bdid (?:a [a-z ]*reset|it again)\b",
        @"\brolled out (?:quota )?resets?\b",
        @"(?<!" + UnderWay + @"[^.!?…]*)\bby " + Resetting + @"\b",
        @"\b(?:then|and) reset (?:5-hour|usage|weekly|limits)\b",
        @"\b(?:limits|quotas) reset for\b",
        @"\b(?:limits|quotas?) are (?:now|all) reset\b",
        @"(?<!\b" + Condition + @"\b[^,:;–—]*)\b(?:limits?|usage|quotas?) (?:was|were)" + Adverbs + @" reset\b(?! (?:by|to|twice|every)\b)",
        @"(?<!\b" + Condition + @"\b[^,:;–—]*)\breset (?:is )?(?:now )?complete\b",
        @"^(?:[^.]*?, )?(?:then |and )?reset (?:everyone's |weekly |5-hour |(?:codex |claude |gemini |the |all )*(?:usage |rate )?(?:limits|quotas?|usage) (?:for|on|across) )",
        // At the start only: "on Friday we reset …" can be the last or the next one.
        @"^(?:and |so |today |this morning |earlier today )*(?:we|i)(?: also| now)? reset (?:the |all |everyone's |your )*(?:[\w-]+ ){0,3}(?:limits?|usage|quotas?)\b" +
        @"(?![^.!?…]*\b(?:every|each|whenever|when|if|at \d|on " + Weekday + @"))",
        @"\bbanked reset is online\b",
        @"\badded a banked reset\b",
        @"\b(?:credited|granted|added)\b[^.!?…;]{0,60}\bbanked (?:[\w-]+ )?resets?\b",
        @"\bbanked (?:[\w-]+ )?resets? (?:have|has) been (?:added|credited|granted)\b",
        @"\bgave\b[^.]*\b(?:banked|reset)\b",
        @"\busable until\b");

    /// <summary>
    /// Says something is done without saying what: not read as the reset when the text also talks about an incident, or goes on
    /// to promise the reset itself.
    /// </summary>
    private static readonly Regex[] DoneBarely = All(@"\b(?:it's|it is|all|resets? (?:is|are)) done\b", @"^done\b");

    private static readonly Regex Incident = R(@"\b(?:outage|incident|issue|bug|maintenance|upgrade|migration|rollout)\b");
    private static readonly Regex ResetIsDone = R(@"\breset\b[^.!?…]*\bdone\b");

    private static readonly Regex[] Now = All(
        @"(?<!by )(?<!be )\b" + Resetting + @"\b",
        UnderWay + @"[^.!?…]*\bby " + Resetting + @"\b",
        @"\b(?:pushed|pressed) the reset button\b",
        @"\bloading a banked reset\b");

    /// <summary>Is being handed out, unless the text goes on to say on which later day it arrives.</summary>
    private static readonly Regex[] Giving = All(@"\bgiving\b[^.]*\breset\b", @"\bis getting another one\b", @"\bwith one free reset\b");

    private static readonly Regex[] Future = All(
        @"\b(?:will|'ll)(?: be)?(?: fully| also| just| soon)? (?:reset|" + Resetting + @"|credit|give|do|come|land)\b",
        @"\b(?:will|'ll) (?:also |then )?(?:add|grant|get|receive)\b[^.!?…]*\breset\b",
        @"\b(?:will|'ll) (?:be (?:added|credited|granted)|(?:be|show up|arrive|appear) in (?:your|every|all)|arrive)\b",
        @"\b(?:will|should|to) be (?:all )?(?:reset|done|propagated|live)\b",
        @"\bgoing to reset\b",
        @"\b(?:about|plan|planning|intend|aim|hoping|expect) to reset\b",
        @"\breset (?:is )?(?:incoming|coming|planned|scheduled)\b",
        @"\btomorrow,? we reset\b",
        @"\blanding tomorrow\b",
        @"^(?:(?:and|it|this|that) )*lands? (?:tomorrow|tonight|later (?:today|this week)|(?:by |at )?(?:the )?(?:end of|eod|eow)|(?:on |by |this )?" + Weekday + @")\b",
        @"\b(?:propagated|done|landed|reset) (?:by|later|tomorrow|soon|on (?:" + Weekday + @"|mon|tue|wed|thu|fri|sat|sun))\b",
        @"\blimits reset for\b[^.!?…]*\b(?:" + Appointment + @"|on christmas)\b",
        @"\b(?:limits|quotas) reset for\b(?:(?!\b(?:because|after|affected|who|hit|from|since|last)\b)[^.!?…])*\b(?:on " + Weekday + @"|at \d{1,2}(?::\d{2})? ?(?:am|pm))\b",
        @"\bresets? (?:is |are )?on (?:the|its|their) way\b",
        @"\breset (?:is )?(?:to follow|soon)\b",
        @"(?:^|\b(?:a|the|full|limit|usage) )reset (?:is )?(?:in (?:an?|a few|\d+) (?:hours?|hrs?|minutes?|mins?)|within (?:an|the) hour)\b",
        @"\breset(?:(?! (?:and|see|so|then|enjoy|today|instead|than)\b) [\w'-]+){1,5} (?:tomorrow|tonight)\b",
        Resetting + @"\b[^.!?…]*\b(?:tomorrow|next week|later (?:today|this week)|on " + Weekday + @")\b");

    /// <summary>A promise in front of a phrase turns it into one: "we'll ship a fix and reset limits".</summary>
    /// <remarks>Without a "will" only when unbroken, "working to fix this and reset …": "it took two hours to fix, and we reset …" is over.</remarks>
    private static readonly Regex Promise = R(
        @"\b(?:will|gonna|(?:going|about) to|plan(?:s|ning)? (?:to|on)|intend to|aim to)\b|'ll\b|" +
        @"\b(?:(?:working|trying|need|want|hop(?:e|ing)|expect|goal is) to(?! (?:thank|apologi[sz]e|say)\b)|give (?:us|me) [^,.!?…]*? to|let(?: me| us|'s))\b(?=[^,.!?…]*\breset)");

    // ---- What a clause is about, and for how many ----

    /// <summary>Something else that got there, "GPT-6.4 has landed", "the fix has propagated": it says nothing about the reset.</summary>
    private static readonly Regex OtherLanding = R(
        @"(?<!\brese[^.!?…]*)\b(?!(?:it|this|that|these|those|they|everything|all|both|ones?|first|second|which|and|now|resets?|limits?|quotas?|usage|rollout|propagation)\b)[\w.'-]+ " +
        @"(?:(?:has|have|is|are)(?: since)?" + Adverbs + @" (?:mostly )?(?:propagated|propagating|landed|done)|should (?:propagate|land|be showing))\b");

    /// <summary>A clause without these can be about anything that was just announced: "back to 100%", "all propagated".</summary>
    private static readonly Regex NamesLimits = R(@"\brese|\blimits?\b|\bquotas?\b|\busage\b");

    private static readonly Regex ItWill = R(@"\b(?:it|they|this|these|everything)(?:'ll| will)\b");

    /// <summary>What is promised is one more reset, or the rest of this one: it takes nothing back from what is said to have happened.</summary>
    private static readonly Regex OneMore = R(
        @"\b(?:again|another|second)\b|\b(?:one|once) more\b|\bmore resets\b|\bnext (?:one|reset)\b|\b(?:the|all) (?:rest|remaining|others|last ones)\b|\beveryone else\b");

    private const string Accounts = @"(?: of)?(?: all| the| our| your)*(?: paid| active| affected| eligible)? (?:users|accounts|people|customers|subscribers)\b";
    private const string Reaches = @"\b(?:rese|landed|propagated)[^.!?…]*\b(?:for|to|on|across) ";
    private const string OnlyThose = @"(?! (?:who|that|affected|impacted|hit))";

    private static readonly Regex Most = R(
        Reaches + @"(?:the )?(?:(?:about |around |roughly |over |nearly |almost |some )*(?:most|[6-9]\d%)|(?:nearly|almost) all)" + Accounts + OnlyThose + "|" +
        @"^(?:and |now )?(?:most|nearly all|almost all|(?:about |over |around )?[6-9]\d%)" + Accounts + @" (?:have|has)\b");

    private static readonly Regex Some = R(
        Reaches + @"(?:the first )?(?:about |around |roughly |over |nearly |almost |some )*(?:half|[1-5]?\d%)" + Accounts + OnlyThose);

    private static readonly Regex ForAll = R(
        @"\brese[^.!?…]*\b(?:for|to) (?:everyone|everybody|all users|all accounts|all of (?:you|them))\b(?! (?:who|that|affected|on|in|of|with|using|impacted|except))");

    // ---- What takes it back ----

    /// <summary>A clause like this proves nothing: negated, conditional, only considered, or for sale.</summary>
    private static readonly Regex[] Veto = All(
        @"(?:\b(?:not|never|yet to)|n't)(?: \w+){0,2} (?:reset|" + Resetting + @"|propagated|landed|done)\b",
        @"\breset (?:did not|didn't|has not|hasn't|have not|haven't) (?:\w+ )?(?:go|gone|work|worked|reach|reached|apply|applied)\b",
        @"\bdecided against rese",
        @"\bno plans? (?:of|for|to)\b[^.!?…]*rese",
        @"\b(?:once|when|after|until|if)\b[^.!?…]*(?:\b(?:is|are|has|have)|'ve)(?: \w+){0,2} (?:reset|propagated|landed|done|live|complete)\b",
        @"\bif (?:we|i|this|it|codex|the)\b[^,.!?…]* (?:hits?|gets?|reach(?:es)?|cross(?:es)?|pass(?:es)?|ships?|lands?|makes?|wins?)\b[^.!?…]*\b(?:limits reset for|" + Resetting + @")\b",
        @"^(?![^.!?…]*\b(?:we're|we are|i'm|i am)(?: now| also| just)? " + Resetting + @")" +
        @"[^.!?…]*\b(?:without|rather than|instead of|looking into|discussing|debating|talking about) (?:[\w']+ ){0,2}rese",
        @"\b(?:thinking about|considering|might|may|should we|whether|hope to|want to)\b[^.!?…]*rese",
        @"\b(?:buy|purchase)\b[^.!?…]*\breset");

    /// <summary>
    /// A reset stated by itself behind something else that is denied or only possible: "…, so we're resetting limits", and in
    /// the notes that report what was done, "Fixed a bug that may have …, then reset limits".
    /// </summary>
    private static readonly Regex Apart = R(
        @"^(?!(?:once|when|until|unless|as soon as|if(?! you))\b)[^.!?…]*?(?:,? so (?=(?:(?:we're|we are|i'm|i am)(?: now| also| just| all)* )?" + Resetting + @"\b)|,? and (?=(?:we're|we are|i'm|i am)(?: now| also| just| all)* " + Resetting + @"\b))|" +
        @"^(?:fixed|shipped|published|launched|released|resolved|patched|corrected|restored|rolled back)\b[^.!?…]*?,? (?:(?=then reset (?:5-hour|usage|weekly|limits|everyone's)\b)|(?=and reset (?:5-hour|usage|weekly|limits|everyone's)\b[^.!?…]*\b(?:for|across) (?:all|every)))");

    /// <summary>What stands apart is conditional itself.</summary>
    private static readonly Regex StillOpen = R(@"\b(?:if|unless|when|only)\b");

    /// <summary>A delay that names what it waits for is not over.</summary>
    private static readonly Regex DelayedUntil = R(@"\b(?:until|till|to|so)\b");

    private const string OutNow = @"(?:(?:now|finally|already) (?:live|rolling out|going out|propagating|landing)|(?:live|rolling out|going out|propagating|landing) (?:now|as we speak))\b";

    /// <summary>"It's rolling out now", said right behind the delay, or in the same clause.</summary>
    private static readonly Regex UnderWayNow = R(@"^(?:(?:and|but|so) )?(?:(?:it|this|the reset)(?:'s| is) )?" + OutNow);
    private static readonly Regex UnderWayInside = R(@", (?:but |and )?(?:(?:it|this)(?:'s| is) )?" + OutNow + @"|\bbut (?:is )?" + OutNow);

    private static readonly Regex[] CalledOff = All(
        @"\breset (?:is |was |has been |got )?(?:cancell?ed|called off|rolled back|reverted)\b",
        @"\breset is off\b(?! (?:to|the)\b)",
        @"\broll(?:ed|ing)? back (?:the|today's|this) reset\b",
        @"\b(?:cancell?(?:ed|ing)|call(?:ed|ing) off) (?:the |tomorrow's |today's |this )?(?:\w+ )?reset\b");

    /// <summary>Not now, or not at all. "Weekly limits won't be reset" only says what a reset leaves out and is not one of these.</summary>
    private static readonly Regex[] NotNow = All(
        @"\bwe (?:won't|will not|aren't going to|are not going to)(?: be)? rese",
        @"\b(?:won't|will not) be reset\b[^.!?…]*\b(?:after all|anymore|today|tonight|tomorrow|this week)\b",
        @"\breset (?:won't|will not|isn't going to|is not going to) (?:happen|land|go out|come)\b(?! with)",
        @"\bhold(?:ing)? off on (?:the|today's|tomorrow's|this) reset\b",
        @"\bno reset (?:today|tonight|tomorrow|this)\b",
        @"\bnot " + Resetting + @"\b[^.!?…]*\b(?:after all|anymore|today|tonight|tomorrow|this week)\b");

    /// <summary>"Pushed to Friday" postpones, "pushed to all accounts" delivers.</summary>
    private const string PushedBack =
        @"(?:back|by|until|to (?:early |late |later |the )?(?:tomorrow|tonight|later|next|\d+(?::\d+)? ?(?:am|pm)?|weekend|end|eod|new year|christmas|holidays|morning|afternoon|evening|" +
        Weekday + "|" + Month + @"))\b";

    private static readonly Regex[] Postponed = All(
        @"\bpostpon(?:e|ed|ing) (?:the |today's |tomorrow's |this |our )?(?:\w+ )?rese",
        @"\bdelay(?:ed|ing)? (?:the|today's|tomorrow's|this) (?:\w+ )?reset",
        @"\breset (?:is |was |has been |got )?(?:delayed|postponed|moved|rescheduled)\b",
        @"\breset (?:has |is )?(?:slipped|slipping|slips) (?:to|by)\b",
        @"\breset (?:is |was |has been |got )?pushed " + PushedBack,
        @"\bpush(?:ed|ing)? (?:the|today's|tomorrow's|this) (?:\w+ )?reset " + PushedBack,
        @"\b(?:moving|moved|reschedul(?:e|ed|ing)) (?:the|today's|tomorrow's) reset\b",
        @"\breset\b[^.!?…]*\binstead of (?:today|tonight)\b");

    // ---- Banked resets ----

    private static readonly Regex IntoBank = R(@"\binto (?:the|your) (?:reset )?bank\b");
    private static readonly Regex Banked = R(@"\bbanked (?:[a-z-]+ )?resets?\b");

    private static readonly Regex GivesBanked = R(
        @"(?<!\b(?:was|were|who) )\b(?:add(?:ed|ing)?|g[ai]v(?:e|es|ing)|load(?:ed|ing)?|credit(?:ed|ing)?|gets?|getting|grant(?:ed|ing)?|received?)\b[^.!?…;]{0,60}\bbanked (?:[a-z-]+ )?resets?\b|" +
        @"\bbanked (?:[a-z-]+ )?reset is online\b");

    private static readonly Regex BankDone = R(@"\b(?:added|credited|put|loaded|gave|given|granted|placed|dropped)\b");
    private static readonly Regex BankNow = R(@"\b(?:adding|crediting|putting|loading|giving|getting|granting)\b");

    // ---- What is reset, and for whom ----

    private static readonly Regex WeeklySame = R(@"\bweekly (?:refresh|reset)(?: time| schedule| day)? (?:is|stays|remains) (?:unchanged|the same)\b");
    private static readonly Regex AntigravityName = R(@"\b(?:antigravity|agy)\b");

    private static readonly Regex GeminiModels = R(
        @"\b(?:reset|" + Resetting + @") (?:everyone's |all |the )*(?:weekly )?((?:gemini|argon|neon|carbon|hydrogen)(?:(?:,? and |, )(?:gemini|argon|neon|carbon|hydrogen))*)(?: model)? (?:weekly )?(?:quotas?|(?:rate )?limits)\b");

    private static readonly Regex CodexModel = R(@"\blimits for (gpt-[0-9][0-9a-z.-]{0,16}codex)\b");
    private static readonly Regex FableModel = R(@"\bget (fable [0-9](?:\.[0-9]{1,2})?) resets\b");
    private static readonly Regex FableLimits = R(@"\b(?:reset|" + Resetting + @") (?:everyone's |all |the |weekly )*fable (?:weekly )?(?:limits?|usage)\b");

    /// <summary>"reset … limits" with a model name in between, or "limits for …" one: the reset is not about everything.</summary>
    private static readonly Regex OnlyModels = R(
        @"\b(?:reset|" + Resetting + @") (?:(?!limits?\b|quotas?\b|usage\b)[\w.,&+'-]+ ){0,6}?" + Family + @",? (?:(?!limits?\b|quotas?\b|usage\b)[\w.,&+'-]+ ){0,6}?(?:limits?|quotas?|usage)\b|" +
        @"\b(?:limits?|quotas?|usage) (?:for|on) (?:the )?(?:new )?" + Family + @"\b(?!(?:'s)?(?: [\w.-]+)? (?:launch|release|day|users))");

    private static readonly string[] ModelNames = ["Gemini", "Argon", "Neon", "Carbon", "Hydrogen"];

    private const string PlanWord = @"(?:go|free|plus|pro|max|ultra|team|business|enterprise|edu|paid|chatgpt|eligible|affected)";

    private static readonly Regex NamedPlans = R(
        @"\b(?:for|to|of|on|across|starting) (?:all |every |each |our |the |accounts? of )*(" + PlanWord + @"(?:(?:,? and |, | & | \+ |/| )" + PlanWord + @")*) (?:users?|subscri[a-z]+|plans?|accounts?|seats?|customers?)\b");

    /// <summary>"We have reset everyone's limits": whoever else the sentence mentions; group 1 is what stands right behind.</summary>
    private static readonly Regex EveryonesLimits = R(
        @"\brese\w* (?:all (?:of )?)?every(?:one|body)'s (?:[\w.-]+ ){0,5}?(?:limits?|quotas?|usage(?! limits?))\b((?:(?!, |,? (?:and|to) (?!(?:all |the )*" + PlanWord + @"\b))[^.!?…])*)");

    private static readonly Regex OnlyAffected = R(
        @"\b(?:everyone|everybody|users?|accounts?|those|anyone) (?:who (?:used|was|were)(?! (?:granted|given|credited|sent))|affected)\b|\baffected (?:users?|accounts?)\b");

    private static readonly Regex SomeUsers = R(@"\b(?:for|to) (?:about |around |over |nearly |roughly |some )*\d[\d,.]*[km]? (?:[a-z]+ )?(?:users|accounts|people)\b");
    private static readonly Regex Except = R(@"\brese[^.!?…]*\b(?:for|to|on|across) [^.!?…]*\b(?:except|excluding|other than|apart from)\b");
    private static readonly Regex SpeaksOfReset = R(@"\brese|\banother one\b");

    // ---- Temporary increases, and dates ----

    private static readonly Regex Multiplier = R(@"(?<!\b(?:max|ultra|pro|plus|team) )\b(?<x>\d{1,2}(?:\.\d)?)x\b|(?<!(?<!\bup )\bto )\b(?<p>\d{1,3})%");
    private static readonly Regex Ceiling = R(@"\bup to $");
    private static readonly Regex HasEnd = R(@"\b(?:until|through)\b[^.]*?\b" + Month);
    private static readonly Regex Raise = R(@"\b(?:rais(?:ed|ing)|lifting|kept|extended|doubled)\b");
    private static readonly Regex PermanentRaise = R(@"\bpermanent \d+%");
    private static readonly Regex NoIncrease = R(@"\b(?:ended|no longer|cancell?ed|discount|price|faster|speed)\b|% off\b|(?:\bnot|\bnever|n't) (?:\w+ )?(?:rais|lift|extend|doubl|kept)");
    private static readonly Regex StartsLater = R(@"\bkicks? in\b|\b(?:will|(?:from|starting|starts|beginning)(?: on)? (?:tomorrow|next|" + Weekday + "|" + Month + @"))|'ll\b");

    private static readonly Regex HasCondition = R(
        @"\beligible\b|\bonly\b|\boff-peak\b|\boutside (?:of )?peak\b|\b(?:on|during|at) (?:weekends?|nights?)\b|\b(?:created|started|opened|subscribed|signed up) (?:before|after|by)\b");

    private static readonly Regex UsDate = R(
        @"\b(" + Month + @")[a-z]*\.? (\d{1,2})(?:st|nd|rd|th)?(?:,? (\d{4}))?(?:,? (?:at )?(\d{1,2})(?::(\d{2}))? ?(am|pm) (?:pt|pst|pdt)\b)?");

    private static Regex[] All(params string[] patterns) => patterns.Select(R).ToArray();

    private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
}
