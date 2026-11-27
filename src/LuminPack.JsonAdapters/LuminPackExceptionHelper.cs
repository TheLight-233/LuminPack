using System.Diagnostics.CodeAnalysis;

namespace LuminPack.JsonAdapters;

/// <summary>Centralizes errors from standalone JSON contract projections.</summary>
internal static class LuminPackExceptionHelper
{
    /// <summary>Ensures that a required argument was supplied.</summary>
    /// <typeparam name="T">The argument type.</typeparam>
    /// <param name="value">The argument value.</param>
    /// <param name="parameter">The argument name.</param>
    /// <returns>The supplied value.</returns>
    internal static T RequireArgument<T>(T? value, string parameter) where T : class =>
        value ?? throw new ArgumentNullException(parameter);

    /// <summary>Checks that a contract reader or mapping produced a nonnull value.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="value">The value to check.</param>
    /// <param name="message">The error to report for a null value.</param>
    /// <returns>The nonnull value.</returns>
    internal static T RequireJsonValue<T>(T? value, string message) where T : notnull =>
        value ?? throw new InvalidDataException(message);

    /// <summary>Rejects an invalid public JSON document.</summary>
    /// <param name="message">The reason for rejection.</param>
    [DoesNotReturn]
    internal static void ThrowInvalidJson(string message) => throw new InvalidDataException(message);
}
