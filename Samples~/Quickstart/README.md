# Quickstart sample

1. Import it from **Package Manager > SplatterVault Voice > Samples > Quickstart**.
2. Add `QuickstartVoice` to any GameObject in a scene with a camera (or set **Head**).
3. Either paste a grant your backend minted into **Pasted Grant Json** (first tests only), or implement
   `RequestLobbyGrantFromYourBackend` and `RequestMatchGrantFromYourBackend` with your authenticated backend calls.
   The backend must receive the device key from `SvVoice.NewDeviceKey()` and pass it as `devicePublicKey` when it
   asks SplatterVault for the grant.
4. Enter Play Mode. Hold **V** (Editor) or the **primary button** on the right controller (Quest) to talk.

## Lobby → match → lobby

The sample follows a player from your home lobby into a match and back:

```csharp
// Home lobby
string key = SvVoice.NewDeviceKey();                                  // to your backend with the lobby request
await SvVoice.ConnectAsync(SvVoiceGrant.FromJson(await LobbyGrant(key)));
await SvVoice.JoinAsync(SvVoiceScope.Lobby);

// Matchmaking found a match: a new key goes with the match request (voice stays in the lobby meanwhile)
key = SvVoice.NewDeviceKey();
await SvVoice.SwitchGrantAsync(SvVoiceGrant.FromJson(await MatchGrant(key)));
await SvVoice.JoinAsync(SvVoiceScope.Proximity);
await SvVoice.JoinAsync(SvVoiceScope.Team);                           // if granted

// Back in the lobby: the first lobby grant is finished, so a new key and a new lobby grant
key = SvVoice.NewDeviceKey();
await SvVoice.SwitchGrantAsync(SvVoiceGrant.FromJson(await LobbyGrant(key)));
await SvVoice.JoinAsync(SvVoiceScope.Lobby);
```

`SwitchGrantAsync` leaves the current grant properly (the relay and SplatterVault's API are told) and connects with
the new one using the key from your latest `NewDeviceKey()`. Joined channels don't carry over, so join after each
switch. The panel's **Enter match** and **Back to lobby** buttons run these steps once the backend calls are
implemented.

The panel lists everyone on the relay's roster with Mute, Block and Report buttons. Mute is local and instant;
Block is stored by SplatterVault and enforced by the relay both ways; Report goes to the studio's review queue.

Push-to-talk is the default. Open mic only works where the game's voice policy allows it.
