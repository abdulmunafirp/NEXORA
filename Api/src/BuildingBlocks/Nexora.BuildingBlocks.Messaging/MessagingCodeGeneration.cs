namespace Nexora.BuildingBlocks.Messaging;

/// <summary>Wolverine handler code loading mode (setting <c>Messaging:CodeGeneration</c>).</summary>
public enum MessagingCodeGeneration
{
    /// <summary>Use handler code generated at build time (<c>dotnet run -- codegen write</c>). Fails fast if it is missing.</summary>
    Static = 0,

    /// <summary>Generate and compile handler code at startup (Development).</summary>
    Dynamic = 1,
}
