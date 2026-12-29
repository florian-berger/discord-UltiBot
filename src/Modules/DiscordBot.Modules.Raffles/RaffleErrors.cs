namespace DiscordBot.Modules.Raffles;

/// <summary>Codes of this module. Their texts are in Resources/Texts.resx, with the prefix "Error.".</summary>
public static class RaffleErrors
{
    public const string NameMissing = "raffles.name_missing";
    public const string NameTooLong = "raffles.name_too_long";
    public const string DescriptionMissing = "raffles.description_missing";
    public const string DescriptionTooLong = "raffles.description_too_long";
    public const string InvalidWinnerCount = "raffles.invalid_winner_count";
    public const string InvalidEnd = "raffles.invalid_end";
    public const string EndOutOfRange = "raffles.end_out_of_range";
    public const string InvalidImage = "raffles.invalid_image";
    public const string TooManyRaffles = "raffles.too_many";

    /// <summary>Also used for raffles in hidden channels.</summary>
    public const string NotFound = "raffles.not_found";

    /// <summary>For members who click the button of a deleted raffle.</summary>
    public const string Gone = "raffles.gone";

    /// <summary>For members who click too late.</summary>
    public const string Closed = "raffles.closed";

    /// <summary>It was drawn or cancelled, maybe by someone else at the same time.</summary>
    public const string AlreadyFinished = "raffles.already_finished";
    public const string NotCompleted = "raffles.not_completed";
    public const string NoWinners = "raffles.no_winners";
    public const string ChooseWinner = "raffles.choose_winner";
    public const string NotAWinner = "raffles.not_a_winner";
    public const string NoCandidates = "raffles.no_candidates";

    /// <summary>The raffle is closed, but Discord could not be asked who is still a member.</summary>
    public const string DrawPostponed = "raffles.draw_postponed";

    /// <summary>The winners are saved, but the message could not be sent yet.</summary>
    public const string ResultPostponed = "raffles.result_postponed";
}
