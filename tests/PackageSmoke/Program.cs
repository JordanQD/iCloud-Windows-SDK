using Skykeep.Sdk;

if (typeof(ICloudClient).Assembly.GetExportedTypes().Any(type => type.Namespace != "Skykeep.Sdk"))
    throw new InvalidDataException("The SDK assembly exports a type outside its public namespace.");

var profile = Directory.CreateTempSubdirectory("Skykeep-package-smoke-");
try
{
    await using var client = new ICloudClient(profile.FullName);
    string actualVersion = await client.Account.GetSdkVersionAsync();
    if (actualVersion != args.Single())
        throw new InvalidDataException($"Unexpected native version {actualVersion}.");

    await client.Account.InitializeAsync();
    if (await client.Account.HasSessionAsync()
        || client.Sync.NotesStatus.Phase != SyncPhase.Idle
        || client.Sync.RemindersStatus.Phase != SyncPhase.Idle)
        throw new InvalidDataException("The SDK did not start with an empty profile and idle sync.");

    Console.WriteLine($"PASS PackageReference, native engine {actualVersion}, account initialization and public sync API");
}
finally
{
    profile.Delete(recursive: true);
}
