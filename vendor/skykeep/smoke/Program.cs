using System.Reflection;
using System.Runtime.InteropServices;

var dll = Path.Combine(AppContext.BaseDirectory, "quince_mobile.dll");
var handle = NativeLibrary.Load(dll);
NativeLibrary.Free(handle);
var method = Assembly.GetExecutingAssembly().GetTypes()
    .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
    .Single(m => m.Name == "EngineVersion" &&
        m.ReturnType == typeof(string) && m.GetParameters().Length == 0);
var version = (string?)method.Invoke(null, null);
Console.WriteLine($"Native engine version: {version}");
if (version != "0.2.1") throw new Exception("Unexpected engine version");
