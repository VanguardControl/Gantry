# Devices that react to the game

This is the groundwork. There is no real device yet, only a test device that writes down what it would have done, and the game doesn't send events yet.
The page for it is only in development builds.

## Rules that every device has to go through

`DeviceControl` is the only way to a device. Each rule has a test in `DeviceTests`.

- **Everything is off at first:** the whole feature, every connection between an event and a device, and every limit, which begin at zero.
- **Limits:** the highest strength, the longest time, the shortest pause between two effects, and the time per hour, for each device and each kind of
  effect. Whatever asks for more gets the limit. A shock is never longer than one second, whatever is set.
- **Nobody else can raise a limit.** Limits are only in a file on this PC and only change on the page. What the game sends has a kind, a strength and a
  cause, and nothing else in it is read.
- **Shocks have a switch of their own,** and only come from things that happen to the player's own character. An effect that another player asked for
  can vibrate or beep, if the player connected that, and never shock. A message that doesn't say who caused it counts as another player's.
- **Stop key:** the Pause key, or another one that the player chose, stops everything at once, from every window, and it stays stopped until the player switches it on again on the page. A real
  device may only be used while that key works.
- **Dead man's handle:** the game says several times a second that it is alive. If that stays out for a second, because it hangs, crashed or lost the
  connection, everything stops. A long effect is only ever given to the device half a second at a time, so it also ends if Gantry itself dies.
- **A change counts at once.** Whoever lowers a limit or switches something off while an effect runs doesn't have to wait for its end.
- **Nobody learns about it:** nothing about devices is written to a log, a report or the history, and nothing is sent.

## What the game sends

One line of JSON for each thing, over a connection that only programs of the same user can open. That connection isn't built yet.

```json
{ "alive": true }
{ "event": "hull_hit", "strength": 40, "cause": "self" }
{ "gone": true }
```

`event` is one of the names in `DeviceEvents`. Others are ignored, because the page doesn't offer them. `strength` goes from 0 to 100. `cause` is `self` for what happens to the player's character, and everything else is another player.
