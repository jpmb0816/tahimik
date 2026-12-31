namespace Tahimik;

/// <summary>Steps for choosing the virtual microphone in other apps. {mic} becomes its name on this PC.</summary>
sealed record AppGuide(string Name, params string[] Steps)
{
    public static readonly AppGuide[] All =
    [
        new("Discord", "Click the gear (User Settings) at the bottom left.", "Open Voice & Video.", "Under Input Device, choose {mic}.", "Set Noise Suppression to None. If you do not see it, choose the Custom input profile first.", "Click Let's Check (Mic Test) and speak."),
        new("Zoom", "Open Settings (the gear), then Audio.", "Under Microphone, choose {mic}.", "Set background noise suppression to Low.", "Click Test Mic and speak. During a call, the arrow beside the Mute button has the same list."),
        new("Microsoft Teams", "Click the three dots at the top, then Settings.", "Open Devices.", "Under Microphone, choose {mic}.", "Turn Noise suppression off.", "During a call, the arrow beside the Mic button has the same list."),
        new("Google Meet", "Join or start a meeting. If the browser asks, allow the microphone.", "Click the three dots at the bottom, then Settings, then Audio.", "Under Microphone, choose {mic}.", "Turn off noise cancellation or Studio sound if you see it."),
        new("Messenger, WhatsApp or Telegram", "Start a call, or open the app's Settings and look for Audio, Calls, Video & voice, or Speakers and Camera.", "Under Microphone, choose {mic}.", "If there is no microphone list, follow “Any other app or game”."),
        new("A website in Chrome or Edge", "Open the website and allow the microphone when the browser asks.", "Look for a microphone list in the website's own settings and choose {mic}.", "No list there? In the browser, open Settings, search for “microphone”, open the Microphone permission page and choose {mic} at the top.", "Reload the website."),
        new("OBS Studio or Streamlabs", "Open Settings, then Audio.", "Set Mic/Auxiliary Audio to {mic}.", "Set the other Mic/Auxiliary entries to Disabled, so your real microphone is not mixed in.", "Remove any noise suppression filter from the microphone in the audio mixer.", "Speak and watch the Mic/Aux meter move."),
        new("Voicemeeter", "In Voicemeeter, click the name of Hardware Input 1.", "Under WDM, choose {mic}.", "Keep Voicemeeter's color panel and gain neutral, so the effects do not add up.", "In Discord or your game, keep using Voicemeeter's output as the microphone."),
        new("Steam voice chat", "In Steam, open Settings, then Voice.", "Set Voice Input Device to {mic}.", "Turn off noise cancellation there.", "Click Start Microphone Test and speak."),
        new("Valorant, Fortnite or Roblox", "Open the game's Settings, then Audio (or Voice Chat).", "Set the voice chat Input Device to {mic}.", "In Roblox, press Esc during a game, open Settings and look for Input Device. Voice chat must be enabled for your account.", "If you changed it while playing, restart the game."),
        new("Audacity or another recorder", "Click Audio Setup, then Recording Device.", "Choose {mic}.", "If it is missing, choose Rescan Audio Devices.", "Record a few seconds and play them back."),
        new("Any other app or game", "First look in the app's settings for Microphone, Input Device or Voice Chat, and choose {mic}.", "If the app has no such setting, it uses the Windows default. Click Windows sound settings below.", "Under Input, choose {mic}.", "Close the app completely and open it again.", "Every app that uses the default microphone will now use this one. Choose your real mic there to undo it.")
    ];
}
