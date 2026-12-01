using System.Runtime.CompilerServices;

namespace Marmotte.Devops;

public static class Runtime
{
    public static PathInfo GetScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

}