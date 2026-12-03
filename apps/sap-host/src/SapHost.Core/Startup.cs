using System;
using System.Collections.Generic;
using System.Text;

namespace SapHost.Core
{
    public enum StartupMode
    {
        OfflineSelfTest,
        OfflineProfileCheck,
        SapClientLaunch
    }

    public enum HostExitCode
    {
        Success = 0,
        InvalidArguments = 2,
        SelfTestFailed = 10,
        UnauthorizedLiveStartup = 20,
        SdkDependencyMissing = 21,
        SdkFailure = 22,
        CompanyNotAuthorized = 23,
        LiveTestFailed = 24
    }

    public sealed class StartupRequest
    {
        private StartupRequest(
            StartupMode mode,
            string sapConnectionArgument,
            bool usesVerifiedSapLaunchContract)
        {
            Mode = mode;
            SapConnectionArgument = sapConnectionArgument;
            UsesVerifiedSapLaunchContract = usesVerifiedSapLaunchContract;
        }

        public StartupMode Mode { get; }

        internal string SapConnectionArgument { get; }

        public bool UsesVerifiedSapLaunchContract { get; }

        public static StartupRequest OfflineSelfTest() =>
            new StartupRequest(StartupMode.OfflineSelfTest, null, false);

        public static StartupRequest OfflineProfileCheck() =>
            new StartupRequest(StartupMode.OfflineProfileCheck, null, false);

        public static StartupRequest SapClient(string connectionArgument, bool usesVerifiedSapLaunchContract) =>
            new StartupRequest(StartupMode.SapClientLaunch, connectionArgument, usesVerifiedSapLaunchContract);

        public override string ToString() => $"StartupRequest(Mode={Mode}, SensitiveArgument=[REDACTED])";
    }

    public sealed class StartupParseResult
    {
        private StartupParseResult(StartupRequest request, HostError error)
        {
            Request = request;
            Error = error;
        }

        public bool IsSuccess => Request != null;

        public StartupRequest Request { get; }

        public HostError Error { get; }

        public static StartupParseResult Success(StartupRequest request) => new StartupParseResult(request, null);

        public static StartupParseResult Failure(string diagnosticCode) => new StartupParseResult(
            null,
            new HostError(HostErrorCode.InvalidInput, "The host startup arguments are invalid.", diagnosticCode));
    }

    public static class StartupParser
    {
        public static StartupParseResult Parse(IReadOnlyList<string> args)
        {
            if (args == null || args.Count == 0)
            {
                return StartupParseResult.Failure("STARTUP_ARGUMENT_MISSING");
            }

            if (args.Count == 1 && string.Equals(args[0], "--self-test", StringComparison.Ordinal))
            {
                return StartupParseResult.Success(StartupRequest.OfflineSelfTest());
            }

            if (args.Count == 1 && string.Equals(args[0], "--verify-package-profile", StringComparison.Ordinal))
            {
                return StartupParseResult.Success(StartupRequest.OfflineProfileCheck());
            }

            if (args.Count == 2 && string.Equals(args[0], "--sap-client", StringComparison.Ordinal))
            {
                return CreateSapRequest(args[1], false);
            }

            // SAP's installed C# samples consume the single SAP-supplied value at argv[1].
            if (args.Count == 1 && !string.IsNullOrWhiteSpace(args[0]) && !args[0].StartsWith("--", StringComparison.Ordinal))
            {
                return CreateSapRequest(args[0], true);
            }

            return StartupParseResult.Failure("STARTUP_ARGUMENT_UNSUPPORTED");
        }

        private static StartupParseResult CreateSapRequest(
            string sensitiveArgument,
            bool usesVerifiedSapLaunchContract)
        {
            if (string.IsNullOrWhiteSpace(sensitiveArgument))
            {
                return StartupParseResult.Failure("SAP_STARTUP_ARGUMENT_EMPTY");
            }

            if (ContainsControlCharacter(sensitiveArgument))
            {
                return StartupParseResult.Failure("SAP_STARTUP_ARGUMENT_CONTROL_CHARACTER");
            }

            return StartupParseResult.Success(StartupRequest.SapClient(
                sensitiveArgument,
                usesVerifiedSapLaunchContract));
        }

        private static bool ContainsControlCharacter(string value)
        {
            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public static class SensitiveDataRedactor
    {
        public static string Redact(string message, params string[] sensitiveValues)
        {
            string sanitized = message ?? string.Empty;
            if (sensitiveValues != null)
            {
                foreach (string value in sensitiveValues)
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        sanitized = sanitized.Replace(value, "[REDACTED]");
                    }
                }
            }

            return sanitized;
        }
    }

    public static class SapAddonIdentifierValidator
    {
        public const int MaximumLength = 1024;

        public static HostResult<string> Validate(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return Invalid("ADDON_IDENTIFIER_MISSING");
            }

            if (value.Length > MaximumLength)
            {
                return Invalid("ADDON_IDENTIFIER_TOO_LONG");
            }

            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return Invalid("ADDON_IDENTIFIER_CONTROL_CHARACTER");
                }
            }

            return HostResult<string>.Success(value);
        }

        private static HostResult<string> Invalid(string diagnosticCode)
        {
            return HostResult<string>.Failure(new HostError(
                HostErrorCode.InvalidInput,
                "The SAP add-on identifier is unavailable or invalid.",
                diagnosticCode));
        }
    }

    public static class DiagnosticTextSanitizer
    {
        public static string Sanitize(string value, int maximumCharacters = 200)
        {
            if (string.IsNullOrEmpty(value) || maximumCharacters <= 0)
            {
                return string.Empty;
            }

            int length = Math.Min(value.Length, maximumCharacters);
            var builder = new StringBuilder(length);
            for (int index = 0; index < length; index++)
            {
                char character = value[index];
                builder.Append(char.IsControl(character) ? '?' : character);
            }

            return builder.ToString();
        }
    }

}
