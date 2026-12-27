# The open service

A small service that Gantry can ask for messages from staff and for the state of the servers, and that takes reports which a player wants to send.
This page is the contract between the two. Whoever writes or runs the service only needs this page.

**No such service exists yet.** Gantry has the client for it, which is tested against a stand-in, and no address. Without an address it does nothing.

## Rules for both sides

- **Only HTTPS.** Gantry follows no redirects, sends no cookies, no account, no login and no device id.
- **Nothing is sent by itself.** A report goes out after a press on "Send", and it is exactly the text that the player has read.
- **What comes back is text.** Gantry shows it as plain text, never as markup or a picture, and opens a link only after a question.
- **JSON in UTF-8**, with the names below. Whoever reads ignores fields it doesn't know. A change that would break an older reader gets a new number
  in the path, and the old path keeps working for at least as long as a Gantry that uses it may join servers.
- **Times** are in UTC, such as `2026-12-27T18:04:00Z`.
- Gantry calls itself `Gantry/<version>`, waits 10 seconds at most and reads 64 KB at most.

## GET /v1/messages

Messages from staff to all players, such as planned work or a known problem. The newest first, 20 at most.

```json
{
  "messages": [
    {
      "id": "2026-12-27-restart",
      "time": "2026-12-27T18:04:00Z",
      "expires": "2026-12-28T00:00:00Z",
      "important": false,
      "title": "Restart Tonight",
      "text": "The server restarts at 22:00 UTC.",
      "link": "https://example.org/restart"
    }
  ]
}
```

`expires`, `important` and `link` can be missing. The title has 100 characters at most and the text 2,000. A message whose `id` was dismissed isn't shown
again, so a changed message needs a new one. Gantry leaves out what has expired, what has no title or text, and links that aren't `https`.

The answer is the same for everybody, so it can be cached. Gantry asks at most every 15 minutes while its window is open.

## GET /v1/status

What an outside monitor and staff know about the servers. One PC can't tell a server that is down from one that it can't reach. This can.

```json
{
  "servers": [
    {
      "address": "ss14s://play.example.org",
      "state": "down",
      "since": "2026-12-27T18:01:00Z",
      "note": "We are on it.",
      "planned": { "from": "2026-12-28T22:00:00Z", "until": "2026-12-28T22:30:00Z" }
    }
  ]
}
```

`state` is `up`, `down` or `planned`, for a break that was announced. Anything else counts as not known. `since`, `note` and `planned` can be missing. A note has 300 characters at most.

## POST /v1/reports

One report that a player wants to send.

```json
{
  "number": "K7Q2-9XWM",
  "kind": "crash",
  "version": "0.43.0",
  "text": "Gantry 0.43.0 crash report, 2026-12-27 18:04 UTC\n..."
}
```

`kind` is `crash` or `connection`. `number` is the random number of the try, which the player can also see. The text has 32,000 characters at most.

| Answer | Meaning |
|---|---|
| 201 with `{ "id": "...", "delete_key": "..." }` | It arrived. The key deletes it again |
| 400 | The report isn't in this form. Gantry doesn't try again |
| 409 | A report with this number and kind is there already |
| 413 | It is too long |
| 429 with `Retry-After` in seconds | Too many from this network. Gantry says how long to wait |
| 5xx, or none | Gantry keeps the report on the PC, and the player can try again |

## DELETE /v1/reports/{id}

With the header `X-Delete-Key`. 204 if it is deleted, 404 if there is none or the key is wrong. The two can't be told apart from outside.

## What the service has to do with reports

- **Treat them as hostile.** Anybody can send anything, so they are shown as plain text, and never opened, run or followed by a program.
- **Keep no address.** It may only be used while the request is handled, for the limit per network. The logs of the web server leave it out too.
- **Delete them after 30 days.**
- **Limits:** 5 reports per hour and network, 64 KB per request, and a limit for all together.
- **Say who runs it** and link the privacy policy on its start page.
