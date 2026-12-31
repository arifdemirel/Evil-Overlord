using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private bool SupportsAccessory(string name) => Wardrobe.Choices.Contains(name) &&
        (name is "none" or "auto" ||
         (_mascot.CharacterName.Replace(" Classic", "") is "Eviling" or "Neuron" or "Weuron" or "Tuteling" &&
          !(name == "scarf" && _mascot.CharacterName == "Tuteling")));

    private void ChooseAccessory(string name)
    {
        _settings.Accessory = name;
        if (_isPrimary) _settings.Save();
        Primary.SavePositions();
    }

    private string WearAccessory(string name)
    {
        if (!SupportsAccessory(name)) return "That accessory doesn't fit this character.";
        ChooseAccessory(name);
        if (name == "auto") return "I'll choose my accessories automatically.";
        return name == "none" ? EventLine("wear.off", "All put away!") : EventLine("wear.on", "How does it look?");
    }

    internal string WhatAmIDoing()
    {
        if (_paused) return "I'm paused.";
        if (IsHiding) return "I'm hiding. Come find me!";
        if (_mascot.IsAsleep) return "I'm asleep. Zzz...";
        if (_mascot.IsRps) return "I'm playing rock, paper, scissors.";
        if (_mascot.IsChanging) return "I'm transforming!";
        if (_mount != null) return "I'm riding on " + _mount._mascot.CharacterName + "'s head.";
        if (_rider != null && !_mascot.IsSinging) return "I'm carrying Tuteling.";
        string state = (_sceneClip ?? _sceneHost?._sceneClip) switch
        {
            "HugAction" => "hug", "TutelBeingThrownAction" or "TutelBeingThrownAction2" => "tutel",
            _ when _dragging => _stroking ? "petted" : "dragged",
            _ when Memory.FocusUntil > DateTimeOffset.Now => "focus",
            _ when _playingWindow != null => "carry",
            _ => _mascot.Activity
        };
        string fallback = state switch
        {
            "slide" => "I'm sliding in my shell!", "photo" => "I’m posing for a photo!", "dance" => "I'm dancing!", "sing" => "I'm singing!", "hug" => "Hugs!",
            "tutel" => "We're playing catch!", "mouse" => _mascot.ChasingCursor ? "I'm chasing the cursor!" : "I'm following the cursor.",
            "wall" => "I'm climbing the wall.", "ceiling" => "I'm on the ceiling.",
            "window" => "I'm on a window.", "perch" => "I'm perched on a ledge.",
            "sit" => "I'm sitting down.", "lie" => "I'm lying down.", "walk" => "I'm walking.",
            "dragged" => "You're carrying me!", "petted" => "I'm getting head pats.",
            "falling" => "I'm in midair!", "askhug" => "I'm waiting for a hug.",
            "carry" => "I'm moving a window.", "focus" => "I'm keeping you company while you focus.",
            "cookie" => "It's snack time!", _ => "I'm right here."
        };
        return EventLine("doing." + state, fallback);
    }

    private LocalPetReply GroupActivities(MainWindow[] group)
    {
        var replies = group.Select(p => (Pet: p, Text: p.WhatAmIDoing())).ToArray();
        var summary = string.Join("\n", replies.Select(r => r.Pet._mascot.CharacterName + ": " + r.Text));
        return new("Everyone", summary, () =>
        {
            foreach (var (pet, text) in replies)
            {
                if (pet == this) pet.Respond(text);
                else if (pet._settings.DialogueBubbles) pet.ShowBubble(text, dialogue: true);
            }
        });
    }

    private string? TryPartnerRequest(string action, string partner)
    {
        if (_gameMode || _busy || !AvailableForPair || _mascot.Meeting || _skit != null ||
            _mascot.IsAsleep || _mascot.Meal != null || _mascot.Tasting != null || HasConversation) return null;
        foreach (string behavior in PartnerRequests.Choices(Account, action, partner, Primary._settings.Throwing,
                     Random.Shared.Next(2) == 0))
            if (SeekPartner(behavior, false))
                return behavior switch
                {
                    "HurlEvil" => "Ready, Evil?",
                    "ThrowTutel" => "Ready, Tuteling?",
                    "AskToBeThrown" => "Catch me!",
                    "AskForHugs" => "Hug, please?",
                    _ => action == "hug" ? "Here I come!" : "Let's play!"
                };
        return null;
    }

    private string PlayTogether(string partner)
    {
        if (_gameMode || _busy || !AvailableForPair || _mascot.Meeting) return "I'm busy right now.";
        return TryPartnerRequest("play", partner) ?? PlayFallback(partner);
    }

    private string PlayFallback(string partner)
    {
        if (_mascot.ChaseCursor(requested: true)) return "I'll chase your cursor!";
        if (partner != "") return "I need a free playmate on this screen.";
        return Summon(true) > 0 ? "I'll chase your cursor!" : "Let me land and finish what I'm doing first.";
    }

    private string ChaseOnce()
    {
        if (_mascot.IsFollowing) return "I'm already following your cursor. Ask me to stop following first.";
        if (_mascot.Focusing) return "Let's finish our focus session first.";
        if (!AvailableForPair || _skit != null || _mascot.ChasingCursor)
            return "Give me a moment to finish what I'm doing.";
        var cursor = System.Windows.Forms.Cursor.Position;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var point = new System.Windows.Point(cursor.X / dpi.DpiScaleX, cursor.Y / dpi.DpiScaleY);
        if (!_mascot.WorkArea.Contains(point)) return "Move your cursor onto my screen first.";
        _mascot.FacePoint(point);
        return _mascot.ChaseCursor(requested: true) ? "I'll chase your cursor!" : "Let me land and finish what I'm doing first.";
    }
}
