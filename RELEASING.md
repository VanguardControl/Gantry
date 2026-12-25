# Releasing

## Keys

There are two key pairs, each made once:

| Key | Signs | Where the private half is |
|---|---|---|
| `client` | Client builds and their list | Two encrypted sticks with two people, and the secret `LUPINE_SIGNING_KEY` in the GitHub environment `release` |
| `launcher` | Launcher updates, once Gantry can update itself | Two encrypted sticks with two people, nowhere else |

Make them on your own PC, never on a build server. Plug in an encrypted stick and run this in the repository, with the stick as the last word:

```
dotnet run --project Gantry.ReleaseTool -- new-key client E:\
dotnet run --project Gantry.ReleaseTool -- new-key launcher E:\
```

On Linux the stick is a folder such as `/media/you/stick`. The tool prints the public key and tells you what to do with both files. It refuses
to write into a repository or a synced folder, never prints the private key and never overwrites one.
