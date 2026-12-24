using Larik.Desktop;

if (args is ["probe", var directory])
{
    return CreateProbe.Run(directory, expectedDigest: null);
}

if (args is ["probe", var target, "--expect", var digest])
{
    return CreateProbe.Run(target, digest);
}

Console.Error.WriteLine("usage: Larik probe <new-directory> [--expect <sha256>]");
return 2;
