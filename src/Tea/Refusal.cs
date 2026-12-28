namespace Teahouse;

/// <summary>A no with a reason. The message is a whole sentence, because a person or an agent reads it.</summary>
public sealed class Refusal(string message) : Exception(message);
