# The connection check

After a failed join, or when the player asks, Gantry tests the way to a server and says in one sentence what it found. This page says what each
test can and can't show, and describes the test that a server can offer.

## What is tested

| Step | How | It shows |
|---|---|---|
| Network | Asks the system | Whether an adapter is up, and whether one looks like a VPN, and whether it is Wi-Fi |
| Router | Ten pings to the player's own router, if the system allows it | Whether the way through the home is already bad |
| Server name | Looks it up | Whether this PC can find the address |
| Account service, server list | One request each to the official services | Whether other addresses work, and whether a login can |
| Web port | The server's `/info` | Whether Gantry can talk to the server at all |
| Game port | One packet that the server has to turn down, a second one if nothing comes back | An answer proves that the port can be reached |
| File channel | Asks for it without a login | Whether that kind of request gets through |
| Line | Five requests to the web port, or the server's own test | How fast and how evenly the server answers |

Nobody else is contacted, and nothing is reported to anybody. The whole check takes 20 seconds at most and can be cancelled.

### Wi-Fi, the route and the server

If the router answers slowly or not every time, the fault is in the player's home, and the check names Wi-Fi or the cable. If the router is fine and the
line to the server is bad, the fault is after the router. A server that says itself that it is busy or full comes first. A router that never answers
says nothing, because many don't.

The page and the text for staff name the three places next to each other: the home, the way after the router, and the server. Each is fine, a problem, or
unknown. A place is only called fine if something went through it well, and a server that doesn't answer at all stays unknown.

### With and without a VPN

Gantry remembers the last checks of the last 30 minutes while it is open. After a check with a VPN and one without, it shows what both say together.

### The number

Every try to join has a random number, and so has every check that the player starts. It is in the connection history on the PC and in the text for
staff. Nothing else is behind it.

The first packet of a join has room for eight bytes that identify the sender, and the engine's server already writes them into some lines of its log.
The game fills them with a hash of the network card. A number has eight letters, so it fits there exactly:

- **The check** sends its number in that place. Nothing in the server's log shows it today, because the server drops that packet without a line.
- **A join:** Gantry gives the number to the game in the environment variable `GANTRY_JOIN_NUMBER`. An engine that doesn't know it ignores it. None
  knows it yet.

So that staff find the number in the server's log, two things are missing:

1. **In the game's engine:** if the variable has the form of a number, its eight letters take the place of the hash in the first packet. Then today's
   servers already have it, in the line "Peer … disconnected while handshake was in-progress" as hexadecimal digits, and in every line that names a
   channel as a decimal number.
2. **In the server's engine:** if the eight bytes are all letters of a number (`23456789ABCDEFGHJKMNPQRSTVWXYZ`), write `K7Q2-9XWM` instead. And write a line
   where there is none today: when a first packet is turned down (server full, too many tries, wrong name of the game), when a login fails, and when a
   player is in the game. Lines about refusals need a limit, or anybody can fill the log.

Anybody can choose these bytes. So the server may write them down, but never let anybody in, keep anybody out or recognize anybody by them.

### The game port, without a change to the server

The first packet of a join carries the name of the game. Gantry sends one with another name. The engine's network library turns that down before
any login ("Wrong application identifier!") and forgets about it. Any refusal proves that the port works in both directions. Three others say more:
the server is full, too many people from one network, or too many tries.

The server counts each such packet as a try. The engine allows three per address and forgets one per minute, and beyond six it goes silent. So
Gantry sends one, and a second one only if nothing came back. It checks the same server once a minute at most.

## What stays unknown

- **Why the game port is silent.** A blocked port, a server that hangs, lost packets and a server that ignores us after too many tries all look the
  same. So Gantry says "didn't answer" and nothing about the player's network.
- **Whether the server is down or only unreachable from here.** One PC can't tell.
- **Packets lost on the game's way.** The web port hides them, because it sends again by itself. Five requests only show a line that is very slow.
- **The file channel's real address.** The server tells it to the game after the login. Gantry tries the usual one.
- **What happens inside the game.** A security program may let Gantry through and stop the game.

## The server's own test

A server can offer this test, and then the check uses it. No server does yet.

### The offer

In `/info`, inside the `lupine` block. `second_port` is optional:

```json
"connection_test": { "version": 1, "second_port": 1213 }
```

The test answers on the game's own port. The second port belongs to another small program with the same test and nothing else. If only the second one
answers, this kind of traffic gets through in general, and the fault is with the game's port or the server.

### The packets

The network library has a "discovery" message that servers ignore today. Questions use its type 136 and answers its type 137, with the library's
usual five bytes in front: the type, two zero bytes, and the length in bits. Numbers have their lowest byte first.

| Bytes | Question (64 bytes) | Answer (33 bytes) |
|---|---|---|
| 0 to 3 | `GCT1` | `GCT1` |
| 4 | 1 hello, 2 echo | The same |
| 5 to 12 | Random, chosen by the asker | The same |
| 13 to 28 | Zeros in a hello, the token in an echo | The token |
| 29 to 30 | Number of the question | The same |
| 31 to 32 | Zeros | How long the main thread has been stuck, in tenths of a second |
| 33 to 63 | Zeros | Not there |

Gantry says hello up to three times, one second apart. If an answer comes, it sends 20 echoes over three seconds and counts what comes back.

### What the server has to do

- **Answer from the network thread,** or a server that hangs would look like a dead port.
- **Never send more than it got.** A question that isn't exactly 64 bytes is ignored. So nobody can use the server to flood others.
- **Token:** the first 16 bytes of an HMAC-SHA256 over the asker's address and port and the current half minute, with a key made at the server's
  start. An echo without a token from this or the last half minute is ignored. So nobody can ask in another address's name.
- **Keep nothing per asker** except counters for the limits, in a table with a fixed size.
- **Limits:** 60 questions in 10 seconds per IPv4 address or per IPv6 /64, and 1,000 per second in all. Beyond that it is silent.
- **Not count as a try of a join.**
- **Say nothing else:** no names, versions or player counts.
- Have a switch to turn it off, which also removes the offer from `/info`.

It faces the open internet, so somebody other than its author has to review it.
