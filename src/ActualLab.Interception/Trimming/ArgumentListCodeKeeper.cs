using ActualLab.Trimming;

namespace ActualLab.Interception.Trimming;

/// <summary>
/// Retains <see cref="ArgumentList"/>-related code needed for .NET trimming scenarios.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "CodeKeepers are used only to retain the code")]
[UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "CodeKeepers are used only to retain the code")]
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "CodeKeepers are used only to retain the code")]
public static partial class ArgumentListCodeKeeper
{
    public static IExtension? Extension { get; set; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void KeepArgumentListArgument<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TArg>()
    {
        if (CodeKeeper.AlwaysTrue)
            return;

        CodeKeeper.Keep<TArg>();
        var tArg = typeof(TArg);
        KeepArgumentListArgument<ArgumentList0, TArg>(
            new ArgumentList0());
        KeepArgumentListArgument<ArgumentListS1, TArg>(
            new ArgumentListS1(ArgumentListType.Get(false, tArg)));
        KeepArgumentListArgument<ArgumentListS2, TArg>(
            new ArgumentListS2(ArgumentListType.Get(false, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS3, TArg>(
            new ArgumentListS3(ArgumentListType.Get(false, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS4, TArg>(
            new ArgumentListS4(ArgumentListType.Get(false, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS5, TArg>(
            new ArgumentListS5(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS6, TArg>(
            new ArgumentListS6(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS7, TArg>(
            new ArgumentListS7(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS8, TArg>(
            new ArgumentListS8(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS9, TArg>(
            new ArgumentListS9(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg)));
        KeepArgumentListArgument<ArgumentListS10, TArg>(
            new ArgumentListS10(ArgumentListType.Get(false, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg, tArg)));
        Extension?.KeepArgumentListArgument<TArg>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void KeepArgumentListArgument<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TList,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TArg>(TList list)
        where TList : ArgumentList
    {
        if (CodeKeeper.AlwaysTrue)
            return;

        CodeKeeper.Keep<TList>();
        list.Get<TArg>(0);
        list.Set<TArg>(0, default!);
    }

    // Nested types

    public interface IExtension
    {
        public void KeepArgumentListArgument<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TArg>();
    }
}
