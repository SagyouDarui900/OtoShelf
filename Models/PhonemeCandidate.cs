namespace OnsoDb.Models;

public sealed record PhonemeCandidate(PhonemeEntry Entry, int Score, string Reason);
