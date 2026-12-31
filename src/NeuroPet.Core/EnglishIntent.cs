using System.Text.RegularExpressions;

namespace NeuroPet.Core;

/// <summary>English requests that can be handled without a model. Match the whole request
/// so quoted text, song titles, reminder labels and ordinary conversation stay intact.</summary>
internal static class EnglishIntent
{
    private static Regex Rule(string pattern) => new(@"\A(?:" + pattern + @")\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly Regex Activity = Rule(
        @"(?:what(?:'re| are| r)? (?:you|u|you guys|you two|you both) (?:even |currently |actually |still )?(?:doing|up to|playing)|whatcha doing|wyd|where (?:are|r) (?:you|u)|(?:are|r) (?:you|u) (?:still |really )?(?:asleep|sleeping|awake|resting|busy|there)|you (?:up|awake|asleep)|what's up with you)(?: right now| now| today)?");
    private static readonly Regex Busy = Rule(
        @"(?:(?:i|we) (?:really |just )?(?:need to|have to|must|gotta|want to|should|wanna) (?:work|study|focus|concentrate|stream|record)|(?:let me|time to|i've got to) (?:work|study|focus|concentrate|stream|record)|(?:i'm|i am|im) (?:trying to (?:work|study|focus|concentrate)|working|studying|streaming|recording|(?:very |really |so |kinda |a bit )?busy|(?:in|on) (?:a|an|the) (?:meeting|class|call|exam|lecture))|i have (?:a|an) (?:meeting|class|call|exam|lecture))(?: now| right now| at the moment)?");
    private static readonly Regex Free = Rule(
        @"(?:you can (?:talk|speak|chat|make noise)|(?:i'm|i am|im) (?:back|home|done|finished|free)|(?:(?:i'm|i am|im) )?(?:done|finished) (?:with )?(?:my )?(?:work|working|studying|homework|meeting|streaming)|(?:the |my )?(?:work|meeting|class|stream) is (?:done|over|finished)|(?:don't|do not) (?:have to )?be (?:so )?quiet|no need to be quiet|speak up)(?: now| again)?");
    private static readonly Regex Outfit = Rule(
        @"(?:wear|put on|change into|switch to|use) (?:a |an |the |your )?(?<item>santa(?:'s)?(?: hat)?|christmas hat|night ?cap|sleeping cap|party(?: hat)?|birthday hat|scarf|lanterns?|lunar lanterns?|beanie|winter hat|pumpkin(?: hat)?|heart(?: headband)?|automatic (?:accessories|outfits|hats)|auto)");
    private static readonly Regex Off = Rule(
        @"(?:(?:remove|take off) (?:the |your )?(?:hat|cap|scarf|headband|lanterns?|accessories|beanie|nightcap|party hat|santa hat)|take (?:the |your )?(?:hat|cap|scarf|headband|lanterns?|beanie|nightcap) off|no (?:hat|accessories))");
    private static readonly Regex Intro = new(@"^(?:(?:please|pls|plz|hey|okay|ok|can you|could you|would you|will you|can u|could u|would you mind|can we|let's|lets|wanna|how about|why don't you|i want you to|i'd like you to)[, ]+)+", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Ending = new(@"[, ]+(?:please|pls|plz|now|for me|right now|a little|for a bit|again)(?:[, ]+(?:please|pls|plz))?$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly (Regex Pattern, string Canonical)[] Requests =
    [
        (Rule(@"(?:what (?:am i|i am|i'm) (?:even |currently |actually )?(?:doing|up to|playing|watching|looking at|working on|reading)|(?:guess|tell me|do you know|see) what (?:i'm|i am|am i) (?:doing|playing|watching|reading|working on)|(?:look at|see|check|watch|read|peek at) my (?:screen|desktop|monitor)|what(?:'s| is) on my (?:screen|desktop|monitor))"), "what am i doing"),
        (Rule(@"(?:what (?:music|song|track) (?:is playing|are you listening to)|what(?:'s| is) (?:playing|the (?:bpm|tempo))|(?:do you |can you )?hear (?:the )?music)"), "what are you listening to"),
        (Rule(@"(?:(?:take|make|snap) (?:a |the )?)?(?:photo|picture|pose|selfie)(?: together)? (?:with|in|on) (?:my|a|the|this) (?:screenshot|game)"), "photo studio"),
        (Rule(@"(?:carry|hold|pick up|wear) (?:the )?(?:turtle|tutel|tuteling|vedal)(?: on your head)?|(?:hop|jump|sit|ride|climb|get) (?:on|onto|up on) (?:her|your|my sister's) head"), "carry turtle"),
        (Rule(@"(?:jump|hop|climb|get) (?:off|down)(?: (?:from )?(?:her|your) head)?|put (?:the )?(?:turtle|tutel|tuteling|vedal) down"), "hop down"),
        (Rule(@"(?:shh+|shush|hush|silence|zip it|shut it|keep it down|keep quiet|be silent|stay silent|leave me alone|stop (?:talking|chatting|yapping|making noise|bothering me|interrupting me)|(?:don't|do not) (?:talk|bother me|disturb me|interrupt me))"), "quiet"),
        (Rule(@"(?:stop|don't|dont|do not|quit|no more|enough) (?:the )?(?:sing|singing|songs?|music)"), "stop singing"),
        (Rule(@"(?:dismiss|recall|remove|get rid of|merge|undo|no more) (?:all )?(?:the |your |my )?(?:clones?|copies|duplicates)|(?:clones|copies) (?:go away|disappear|vanish|come back|leave|begone)"), "recall clones"),
        (Rule(@"(?:clone|split|duplicate|multiply|copy)(?: yourself| yourselves| up| in two| into two)|make (?:a |another |me a )?(?:clone|copy)|duplicate|multiply"), "clone"),
        (Rule(@"(?:change|turn|transform|go|switch) back(?: to normal)?|be yourself"), "change back"),
        (Rule(@"(?:transform|turn|change) (?:into (?:a witch|weuron)|yourself)|do some magic|become a witch|shapeshift"), "transform"),
        (Rule(@"(?:talk|chat|speak|gossip) (?:(?:with|to) (?:each other|one another|your sister|neuro|evil)|among yourselves|together)|(?:you two|you both|sisters|both of you) (?:talk|chat|gossip)"), "banter"),
        (Rule(@"(?:sing|sing me|sing us) (?:something|a song|a little song)|sing for (?:me|us)|singing"), "sing"),
        (Rule(@"(?:do |open )?karaoke"), "karaoke"),
        (Rule(@"(?:throw|toss|hurl|yeet|fling|chuck) (?:the )?(?:turtle|tutel|tuteling|vedal)|throw me"), "throw turtle"),
        (Rule(@"(?:throw|toss|hurl|yeet|fling|chuck) (?:evil|eviling)"), "throw evil"),
        (Rule(@"(?:give me |give us |can i (?:get|have) |i (?:need|want|could use) |i'd (?:love|like) )?(?:a |some )?(?:hugs?|cuddles?|snuggles?|an embrace)|(?:hug|cuddle|snuggle|embrace)(?: me| each other| your sister| evil| neuro)|hugging"), "hug"),
        (Rule(@"play(?: with me| together| tag| outside| around| a game| games| something)?|go play|playtime"), "play"),
        (Rule(@"(?:go (?:and )?)?play (?:with )?(?:the )?(?:tutel|turtle|vedal|tuteling)"), "play with tutel"),
        (Rule(@"(?:go (?:and )?)?play (?:with )?(?:neuro(?:-sama)?|neuron|nwero|weuron|your sister|evil(?:-sama)?|eviling)"), "play with sister"),
        (Rule(@"(?:say |everyone say )?cheese|(?:take|snap|get|shoot) (?:us |me )?(?:(?:a|one|another|one more) )?(?:group |family )?(?:photo|selfie|picture|pic|portrait)(?: of (?:us|everyone|you all|the group))?|(?:pose|smile) for (?:a|the) (?:camera|picture|photo)|(?:photo|picture|selfie) time"), "group photo"),
        (Rule(@"(?:save|record|export|clip) (?:that|(?:the )?(?:past|last|previous) (?:10|ten) (?:seconds?|secs?)|(?:(?:a|the) )?(?:replay |animated )?gif|(?:a |the )?replay)(?: as (?:a )?gif)?|clip that moment"), "save gif"),
        (Rule(@"(?:come|coming)(?: here| over| closer| to me| back| near| this way| at once| over here)?|c'mere|cmere|comere|over here|get over here"), "come here"),
        (Rule(@"follow me|follow (?:my |the )?(?:cursor|mouse)"), "follow me"),
        (Rule(@"chase (?:my |the )?(?:mouse|cursor)(?: once)?"), "chase cursor"),
        (Rule(@"stop (?:following|chasing)(?: me| (?:my |the )?(?:cursor|mouse))?"), "stop following"),
        (Rule(@"(?:(?:show me|do|start|try|perform) (?:the |a |your )?)?lonely ?danc(?:e|ing)(?: together| with me| for me)?"), "lonely dance"),
        (Rule(@"(?:some ?one|somebody) tells? vedal(?: .{1,35})?|(?:(?:there's|there is) a )?problem with (?:my|your|her) ai"), "tell vedal"),
        (Rule(@"(?:dance|dancing|boogie)(?: with me| a little| for us)?|(?:show me|do) (?:a |your )?(?:little )?dance|bust a move"), "dance"),
        (Rule(@"(?:go (?:to )?sleep|sleep|nap|a nap|take a nap|have a nap|get some sleep|rest|doze(?: off)?|go to bed)"), "sleep"),
        (Rule(@"(?:(?:let's |lets |let us )?(?:play )?hide(?: and |-and-| & |&| n | n' |n)seek|go hide)"), "hide and seek"),
        (Rule(@"(?:(?:i (?:choose|pick|throw)|i'll (?:pick|choose|throw)|my sign is) rock|✊\uFE0F?)"), "rock"),
        (Rule(@"(?:(?:i (?:choose|pick|throw)|i'll (?:pick|choose|throw)|my sign is) scissors|✌\uFE0F?)"), "scissors"),
        (Rule(@"(?:(?:i (?:choose|pick|throw)|i'll (?:pick|choose|throw)|my sign is) paper|✋\uFE0F?)"), "paper"),
        (Rule(@"(?:bring(?: me)? |get(?: me)? |show(?: me)? |start |have |i want )?(?:a |my |the )?birthday (?:cake|party)"), "birthday cake"),
        (Rule(@"(?:(?:let's )?(?:practice|rehearse|start|try) (?:the )?(?:new year(?:'s|s)? )?count ?down|(?:practice|rehearse) (?:for )?new year(?:'s|s)?|new year(?:'s|s)? (?:count ?down|rehearsal|practice))"), "countdown"),
        (Rule(@"(?:(?:let's )?(?:show|launch|set off|light|start|do|shoot|i want to see|i want|see) (?:me )?(?:some |the )?)?fireworks?(?: show)?"), "fireworks"),
        (Rule(@"lay down|lie down|lying down"), "lie down"),
        (Rule(@"nighty night|gn|good ?night"), "good night"),
        (Rule(@"sit(?: down| here| with me)?|sitting down|(?:have|take) a seat"), "sit"),
        (Rule(@"wake up|rise and shine"), "wake up")
    ];

    internal static string Normalize(string original)
    {
        if (original.Length is 0 or > 180) return original;
        string line = Regex.Replace(original.ToLowerInvariant().Replace('’', '\''), @"\s+", " ");
        if (Busy.IsMatch(line)) return "quiet";
        if (Free.IsMatch(line)) return "talk again";
        string request = Intro.Replace(line, "");
        if (Activity.IsMatch(request)) return "what are you doing";
        // Preserve arbitrary titles, especially 'Sing ... Please' and 'Sing ... Again'.
        if (request.StartsWith("sing ") && request is not ("sing something" or "sing a song" or "sing me a song" or "sing us a song" or "sing for me" or "sing for us" or "sing a little song")) return original;
        request = Ending.Replace(request, "");
        if (Activity.IsMatch(request)) return "what are you doing";
        if (Off.IsMatch(request)) return "wear none";
        if (Outfit.Match(request) is { Success: true } outfit)
        {
            string name = outfit.Groups["item"].Value.Split(' ')[0];
            return "wear " + (name switch
            {
                "night" or "sleeping" => "nightcap", "christmas" or "santa's" => "santa",
                "birthday" => "party", "lantern" or "lanterns" => "lunar", "automatic" => "auto",
                "winter" => "beanie", _ => name
            });
        }
        foreach (var (pattern, command) in Requests)
            if (pattern.IsMatch(request)) return command;
        return original;
    }
}
