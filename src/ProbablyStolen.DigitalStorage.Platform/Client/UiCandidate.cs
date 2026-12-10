using System;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal enum UiBuildErrorCode
{
    InvalidParent,
    PrefabUnavailable,
    RequiredComponentMissing,
    BuildFailed
}

internal sealed class UiBuildError
{
    internal UiBuildError(UiBuildErrorCode code, string message) => (Code, Message) = (code, message);
    internal UiBuildErrorCode Code { get; }
    internal string Message { get; }
    public override string ToString() => Message;
}

internal sealed class UiBuildResult<T> where T : class
{
    private UiBuildResult(T? value, UiBuildError? error) => (Value, Error) = (value, error);
    internal T? Value { get; }
    internal UiBuildError? Error { get; }
    internal static UiBuildResult<T> Success(T value) => new(value, null);
    internal static UiBuildResult<T> Failure(UiBuildError error) => new(null, error);
}

internal static class UiCandidate
{
    internal static UiBuildResult<T> Build<TRoot, T>(string name, Func<TRoot?> create, Func<TRoot, T> bind,
        Action<TRoot> discard) where TRoot : class where T : class
    {
        TRoot? root = null;
        try
        {
            root = create();
            return root == null
                ? UiBuildResult<T>.Failure(new UiBuildError(UiBuildErrorCode.PrefabUnavailable,
                    $"Cannot build '{name}': the prefab is unavailable."))
                : UiBuildResult<T>.Success(bind(root));
        }
        catch (Exception error)
        {
            if (root != null) discard(root);
            var code = error is UiMissingComponentException ? UiBuildErrorCode.RequiredComponentMissing : UiBuildErrorCode.BuildFailed;
            var detail = error is UiMissingComponentException ? error.Message : error.GetType().Name;
            return UiBuildResult<T>.Failure(new UiBuildError(code, $"Cannot build '{name}': {detail}"));
        }
    }
}

internal sealed class UiMissingComponentException : InvalidOperationException
{
    internal UiMissingComponentException(string part) : base($"required {part} is missing.") { }

    internal static T Require<T>(T? component, string part) where T : class =>
        component ?? throw new UiMissingComponentException(part);
}
