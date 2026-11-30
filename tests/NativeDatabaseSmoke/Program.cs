using System.Reflection;
using Skykeep.Sdk;

await using var client = new ICloudClient(args[0]);
await client.Account.InitializeAsync();
if (!await client.Account.HasSessionAsync())
    throw new InvalidDataException("SDK did not read the dummy session from Windows Credential Manager.");
if (args[1] == "signout")
{
    await client.Account.SignOutAsync();
    if (await client.Account.HasSessionAsync())
        throw new InvalidDataException("SDK kept the dummy session after sign-out.");
    Console.WriteLine("PASS native keyring readback in a new process and local sign-out");
    return;
}

// Only in this offline fixture. Never call Reopen/SignIn for the dummy session.
typeof(ICloudClient).GetMethod("Route", BindingFlags.Instance | BindingFlags.NonPublic)!
    .Invoke(client, [SessionRoute.Library]);
if ((await client.Notes.GetFoldersAsync()).Count != 0
    || (await client.Notes.GetNotesAsync()).Count != 0
    || (await client.Notes.SearchAsync("fixture")).Count != 0
    || (await client.Reminders.GetListsAsync()).Count != 0
    || (await client.Reminders.GetCountsAsync()).All != 0
    || (await client.Reminders.GetAllRemindersAsync()).Count != 0
    || await client.Reminders.GetUnsentChangesAsync() != 0)
    throw new InvalidDataException("The temporary account library is not empty.");
Console.WriteLine("PASS native keyring read and empty Notes/Reminders library reads");
