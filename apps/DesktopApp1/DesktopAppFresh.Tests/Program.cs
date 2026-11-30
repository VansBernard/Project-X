using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopAppFresh.Tests
{
	internal static class Program
	{
		private static void Main(string[] args)
		{
			if (args.Length == 3 && args[0] == "--verify-api-license")
			{
				using var document = JsonDocument.Parse(File.ReadAllText(args[1]));
				var fixture = document.RootElement;
				var scenario = args[2];
				var payloadJson = fixture.GetProperty("signedPayload").GetRawText();
				if (scenario == "tampered")
				{
					var payloadNode = JsonNode.Parse(payloadJson) ?? throw new InvalidDataException("Signed payload is empty.");
					payloadNode["licenseKeyHash"] = "00";
					payloadJson = payloadNode.ToJsonString();
				}
				using var payloadDocument = JsonDocument.Parse(payloadJson);
				var deviceId = fixture.GetProperty("deviceId").GetString() ?? string.Empty;
				var contractId = fixture.GetProperty("contractId").GetString() ?? string.Empty;
				var hardwareFingerprint = fixture.GetProperty("hardwareFingerprint").GetString();
				var trustedNow = DateTime.UtcNow;
				if (scenario == "wrong-device") deviceId += "-wrong";
				if (scenario == "wrong-contract") contractId += "-wrong";
				if (scenario == "wrong-hardware") hardwareFingerprint += "-wrong";
				if (scenario == "expired")
					trustedNow = DateTime.Parse(payloadDocument.RootElement.GetProperty("expiresAt").GetString()!).AddSeconds(1);
				if (scenario == "not-yet-issued")
					trustedNow = DateTime.Parse(payloadDocument.RootElement.GetProperty("issuedAt").GetString()!).AddTicks(-1);

				var result = DesktopAppFresh.LicenseVerifier.Verify(
					payloadDocument.RootElement,
					fixture.GetProperty("signature").GetString() ?? string.Empty,
					deviceId,
					contractId,
					hardwareFingerprint,
					trustedNow);
				var passed = scenario switch
				{
					"valid" => result.Valid,
					"wrong-device" or "wrong-contract" => result.SignatureValid && !result.Issued && !result.Valid,
					"wrong-hardware" => result.SignatureValid && !result.HardwareBound && !result.Valid,
					"expired" => result.SignatureValid && !result.NotExpired && !result.Valid,
					"not-yet-issued" => result.SignatureValid && !result.Issued && !result.Valid,
					"tampered" => !result.SignatureValid && !result.Valid,
					_ => false
				};
				Console.WriteLine($"scenario={scenario}; passed={passed}");
				if (!passed) Environment.ExitCode = 1;
				return;
			}

			if (args.Length == 3 && args[0] == "--verify-registration-draft")
			{
				Environment.ExitCode = RegistrationDraftStoreTests.VerifyPersistedDraft(args[1], args[2]) ? 0 : 1;
				return;
			}

			LicenseVerifierTests.Run();
			Console.WriteLine("DESKTOP_LICENSE_VERIFIER_TESTS_OK");
			TemporaryVoucherCreditPolicyTests.Run();
			Console.WriteLine("TEMPORARY_VOUCHER_CREDIT_POLICY_TESTS_OK");
			DesktopAppFresh.RecoveryPolicyTests.Run();
			AppHealthMonitorTests.Run();
			RegistrationDraftStoreTests.Run();
			Console.WriteLine("DESKTOP_RECOVERY_POLICY_TESTS_OK");
		}
	}
}
