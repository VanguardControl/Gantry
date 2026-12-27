# Devices that react to the game

Real devices are gamepads, Lovense toys and whatever Intiface Central drives, and all of them only vibrate. None of the drivers has been tried with a real
device yet, only with stand-ins. The game doesn't send events yet, so for now only "Try It" sets something off. The page is only in development builds.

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
  device may only be used while that key works, also together with Shift, Ctrl and Alt.
- **A stop has to work.** If a device doesn't confirm it, Gantry repeats it until it does, and sends that device nothing else before. An order that is
  still on its way is broken off. Orders to one device never overlap, and they don't run on the
  thread of the page, so a page that hangs can't hold up a stop.
- **Dead man's handle:** the game says several times a second that it is alive. If that stays out for a second, because it hangs, crashed or lost the
  connection, everything stops. A long effect is only ever given to the device half a second at a time, so it also ends if Gantry itself dies.
- **Closing Gantry** stops everything too, and waits up to two and a half seconds until every device has heard it. The same happens before the message
  after a crash of Gantry.
- **A change counts at once.** Whoever lowers a limit or switches something off while an effect runs doesn't have to wait for its end.
- **The time per hour goes on after a restart.** `devices.json.used` says when which device ran in the last hour, but not why. It is deleted when there
  was nothing. If it can't be read or can't be right, the hour counts as used up, and the file stays as it is until that hour is over.
- **Only one Gantry at a time.** While devices are on, a copy of Gantry holds the file `devices.json.lock`. Another copy can't use real devices then, or
  each would count an hour of its own.
- **Nobody learns about it:** nothing about devices is written to a log, a report or the history, and nothing is sent.

## The devices

`DeviceControl` ends every effect when its time is over. `VibratingDevice` is what the devices share: if nobody ended an effect 0.15 s after its time, a
timer in there does it, and tries until it worked. A
strength is rounded down to the steps of the device, so with a low limit nothing may happen at all.

| Device | How | If Gantry dies while it vibrates | Written from |
|---|---|---|---|
| Gamepad | XInput, part of Windows. All gamepads that are plugged in get the same. Windows only | Not known yet, has to be tried | Microsoft's page on `XInputSetState` |
| Lovense | Orders to the Lovense Remote app at the address that the player types in. All toys get the same | It ends after two seconds at most, because the app takes no shorter order | Lovense's Standard API, "By local application" |
| Intiface | A web socket to Intiface Central, version 3 or later. Every motor in its list gets the same | Intiface stops everything when the connection ends, by its description | The Buttplug protocol, version 4 |

- **Lovense and Intiface are for adults** and have a switch of their own, which is off at first. Nothing is contacted before it is on.
- **Only this PC and the home network.** Another address isn't used, so no order goes to the internet. The certificate of the Lovense app is for names
  like `192-168-1-20.lovense.club`. Gantry checks it, but connects to the address that the player typed in and asks no DNS server.
- **Intiface on another PC** has to want a ping at least every two seconds. Otherwise it wouldn't notice that the network is gone, and the toy would go on.
  Without that, Gantry doesn't use it and says so. On this PC it notices at once.
- **A gamepad that is gone** while it shakes counts as stopped after three seconds, so that it doesn't hold up the page or closing. As soon as it is back,
  Gantry sends it the stop. Only gamepads that shook get one.
- **Looking for devices** only happens when the player presses the button.

## Before the first real use

In this order, and with low limits throughout. Whatever doesn't do what it says here ends the test.

1. **The test device:** the list of recent events shows what the limits make of each effect.
2. **A gamepad on the table:**
   - "Try It" ends by itself.
   - The stop key in the middle of an effect stops it.
   - A lower limit in the middle of an effect counts at once.
   - Closing Gantry stops it.
   - Ending Gantry in the Task Manager stops it. Nobody knows yet whether it does.
   - Unplugging the gamepad while it shakes and plugging it in again leaves it still.
   - Sending the PC to sleep while it shakes leaves it still, also after waking up.
3. **A Lovense toy on the table:** the same, and then the phone's Wi-Fi off in the middle of an effect. It ends within about two seconds.
4. **A toy on the table through Intiface on this PC:** first look in Intiface's log whether it accepts `StopCmd`. Then the same as with the gamepad.
5. **The same through Intiface on another PC,** and then the network off in the middle of an effect.
6. **Worn only after all of that.**

## What the game sends

One line of JSON for each thing, over a connection that only programs of the same user can open. That connection isn't built yet.

```json
{ "alive": true }
{ "event": "hull_hit", "strength": 40, "cause": "self" }
{ "gone": true }
```

`event` is one of the names in `DeviceEvents`. Others are ignored, because the page doesn't offer them. `strength` goes from 0 to 100. `cause` is `self` for what happens to the player's character, and everything else is another player.
