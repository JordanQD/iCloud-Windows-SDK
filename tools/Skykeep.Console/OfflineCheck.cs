using Skykeep.Sdk;

internal static class OfflineCheck
{
    internal static async Task<int> RunAsync(bool checkCredentials)
    {
        var directory = Directory.CreateTempSubdirectory("Skykeep-sdk-smoke-");
        try
        {
            await using var client = new ICloudClient(directory.FullName);
            Console.WriteLine($"PASS SDK load/version {await client.Account.GetSdkVersionAsync()}");
            await client.Account.InitializeAsync();
            if (await client.Account.HasSessionAsync())
                throw new InvalidOperationException("Unexpected session in the temporary profile.");
            Console.WriteLine("PASS SDK Start, Account initialization and empty profile readback");

            try
            {
                await client.Notes.GetFoldersAsync();
                throw new InvalidDataException("The signed-out service unexpectedly allowed a library read.");
            }
            catch (InvalidOperationException)
            {
                Console.WriteLine("PASS library reads require a signed-in account");
            }

            if (Directory.EnumerateFiles(directory.FullName, "library.db", SearchOption.AllDirectories).Any())
                throw new InvalidDataException("The SDK opened an account library without an account.");
            Console.WriteLine("PASS account database is lazy in a signed-out profile");

            if (checkCredentials)
            {
                await client.Account.VerifySecretStoreAsync();
                Console.WriteLine("PASS Credential Manager write/read/update/delete");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL {error.GetType().Name}: {error.Message}");
            return 1;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
