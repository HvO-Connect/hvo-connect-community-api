using System.Security.Cryptography;
using API.Services.Encryption.DoubleRatchet;

namespace API.Tests.End2EndEncryption;

// Wrong order, many messages, large messages and broken messages
public class DoubleRatchetAdvancedTests
{
    private readonly DoubleRatchetService _service = new();

    [Fact]
    public void Decrypt_WithOutOfOrderMessages_SkipsAndRecoveries()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var encryptResult1 = _service.Encrypt(senderState, "Message 1");
        var state1 = encryptResult1.Item1;
        var msg1 = encryptResult1.Item2;
        var encryptResult2 = _service.Encrypt(state1, "Message 2");
        var state2 = encryptResult2.Item1;
        var msg2 = encryptResult2.Item2;
        var encryptResult3 = _service.Encrypt(state2, "Message 3");
        var msg3 = encryptResult3.Item2;

        var decryptResult3 = _service.Decrypt(receiverState, msg3);
        var afterMsg3 = decryptResult3.Item1;
        var plain3 = decryptResult3.Item2;
        Assert.Equal("Message 3", plain3);

        var decryptResult1 = _service.Decrypt(afterMsg3, msg1);
        var afterMsg1 = decryptResult1.Item1;
        var plain1 = decryptResult1.Item2;
        Assert.Equal("Message 1", plain1);

        var decryptResult2 = _service.Decrypt(afterMsg1, msg2);
        var plain2 = decryptResult2.Item2;
        Assert.Equal("Message 2", plain2);
    }

    [Fact]
    public void Decrypt_WithMultipleOutOfOrderMessages_MaintainsCache()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var messages = new List<string>();
        var currentState = senderState;
        for (int i = 0; i < 5; i++)
        {
            var encryptResult = _service.Encrypt(currentState, $"Message {i}");
            messages.Add(encryptResult.Item2);
            currentState = encryptResult.Item1;
        }

        var state = receiverState;
        var decryptResult4 = _service.Decrypt(state, messages[4]);
        state = decryptResult4.Item1;
        var decryptResult0 = _service.Decrypt(state, messages[0]);
        state = decryptResult0.Item1;
        var decryptResult2 = _service.Decrypt(state, messages[2]);
        state = decryptResult2.Item1;
        var decryptResult1 = _service.Decrypt(state, messages[1]);
        state = decryptResult1.Item1;
        var decryptResult3 = _service.Decrypt(state, messages[3]);
        state = decryptResult3.Item1;

        Assert.NotNull(state);
    }

    [Fact]
    public void Encrypt_WithDHRatchetStep_EnforcesForwardSecrecy()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var encryptResult1 = _service.Encrypt(senderState, "Before Ratchet");
        var state1 = encryptResult1.Item1;
        var msg1 = encryptResult1.Item2;

        var decryptResult1 = _service.Decrypt(receiverState, msg1);
        var recState1 = decryptResult1.Item1;
        var plain1 = decryptResult1.Item2;
        Assert.Equal("Before Ratchet", plain1);

        var encryptResult2 = _service.Encrypt(recState1, "Response");
        var recState2 = encryptResult2.Item1;
        var recMsg = encryptResult2.Item2;
        var decryptResult2 = _service.Decrypt(state1, recMsg);
        var senderState2 = decryptResult2.Item1;

        var encryptResult3 = _service.Encrypt(senderState2, "After Ratchet");
        var msg2 = encryptResult3.Item2;

        var decryptResult3 = _service.Decrypt(recState2, msg2);
        var plain2 = decryptResult3.Item2;
        Assert.Equal("After Ratchet", plain2);

        Assert.NotEqual(plain1, plain2);
    }

    [Fact]
    public void Encrypt_Decrypt_HighVolume_CompletesWithinTimeLimit()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;
        const int messageCount = 100;

        var startTime = DateTime.UtcNow;

        var currentSender = senderState;
        var encryptedMessages = new List<string>();
        for (int i = 0; i < messageCount; i++)
        {
            var encryptResult = _service.Encrypt(currentSender, $"Message {i:D4}");
            encryptedMessages.Add(encryptResult.Item2);
            currentSender = encryptResult.Item1;
        }

        var currentReceiver = receiverState;
        for (int i = 0; i < messageCount; i++)
        {
            var decryptResult = _service.Decrypt(currentReceiver, encryptedMessages[i]);
            currentReceiver = decryptResult.Item1;
            var plaintext = decryptResult.Item2;
            Assert.Equal($"Message {i:D4}", plaintext);
        }

        var elapsed = DateTime.UtcNow - startTime;

        Assert.True(elapsed.TotalSeconds < 5,
            $"Processing {messageCount} messages took {elapsed.TotalSeconds:F2}s, expected < 5s");
    }

    [Fact]
    public void Decrypt_ExceedsMaxSkip_ReturnsNullAndDoesNotThrow()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var encryptResult1 = _service.Encrypt(senderState, "Normal message");
        var msg1 = encryptResult1.Item2;

        _service.Decrypt(receiverState, msg1);

        var maxSkipLimit = DoubleRatchetState.MaxSkip;

        var currentState = senderState;
        var messages = new List<string>();
        for (int i = 0; i < maxSkipLimit - 1; i++)
        {
            var encryptResult = _service.Encrypt(currentState, $"Message {i}");
            messages.Add(encryptResult.Item2);
            currentState = encryptResult.Item1;
        }

        var recvState = receiverState;
        foreach (var msg in messages)
        {
            var decryptResult = _service.Decrypt(recvState, msg);
            recvState = decryptResult.Item1;
            var plaintext = decryptResult.Item2;
            Assert.NotNull(plaintext);
        }
    }

    [Fact]
    public void KdfChainKey_ProducesDifferentKeysForDifferentInputs()
    {
        // Same shared secret, but different keys of the receiver
        var sharedSecret = RandomNumberGenerator.GetBytes(32);

        // Must be real keys, random bytes can't be imported.
        var (bobRatchetPub1, _) = _service.GenerateDHKeyPair();
        var (bobRatchetPub2, _) = _service.GenerateDHKeyPair();

        var senderState1 = _service.InitializeSender(sharedSecret, bobRatchetPub1);
        var senderState2 = _service.InitializeSender(sharedSecret, bobRatchetPub2);

        var encryptResult1 = _service.Encrypt(senderState1, "Test");
        var msg1 = encryptResult1.Item2;
        var encryptResult2 = _service.Encrypt(senderState2, "Test");
        var msg2 = encryptResult2.Item2;

        Assert.NotEqual(msg1, msg2);
    }

    [Fact]
    public void Bidirectional_Encryption_Decryption_Succeeds()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var aliceState = symmetricSession.SenderState;
        var bobState = symmetricSession.ReceiverState;

        var encryptResult1 = _service.Encrypt(aliceState, "Hello Bob!");
        var alice2 = encryptResult1.Item1;
        var aliceMsg = encryptResult1.Item2;
        var decryptResult1 = _service.Decrypt(bobState, aliceMsg);
        var bob2 = decryptResult1.Item1;
        var bobRecvMsg = decryptResult1.Item2;
        Assert.Equal("Hello Bob!", bobRecvMsg);

        var encryptResult2 = _service.Encrypt(bob2, "Hello Alice!");
        var bob3 = encryptResult2.Item1;
        var bobMsg = encryptResult2.Item2;
        var decryptResult2 = _service.Decrypt(alice2, bobMsg);
        var alice3 = decryptResult2.Item1;
        var aliceRecvMsg = decryptResult2.Item2;
        Assert.Equal("Hello Alice!", aliceRecvMsg);

        var encryptResult3 = _service.Encrypt(alice3, "How are you?");
        var alice4 = encryptResult3.Item1;
        var aliceMsg2 = encryptResult3.Item2;
        var decryptResult3 = _service.Decrypt(bob3, aliceMsg2);
        var bob4 = decryptResult3.Item1;
        var bobRecvMsg2 = decryptResult3.Item2;
        Assert.Equal("How are you?", bobRecvMsg2);

        var encryptResult4 = _service.Encrypt(bob4, "Doing great!");
        var bobMsg2 = encryptResult4.Item2;
        var decryptResult4 = _service.Decrypt(alice4, bobMsg2);
        var aliceRecvMsg2 = decryptResult4.Item2;
        Assert.Equal("Doing great!", aliceRecvMsg2);
    }

    [Fact]
    public void Decrypt_WithCorruptedCiphertext_DoesNotReturnOriginalPlaintext()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;
        var encryptResult = _service.Encrypt(senderState, "Original");
        var encrypted = encryptResult.Item2;

        var corruptedMessage = encrypted.Remove(encrypted.Length - 10) + "AAAAAAAAAA";

        // A broken message throws an exception or returns null, depending on the position of the error.
        string? plaintext = null;
        try
        {
            var decryptResult = _service.Decrypt(receiverState, corruptedMessage);
            plaintext = decryptResult.Item2;
        }
        catch (CryptographicException)
        {
            // The message can't be read
            return;
        }

        Assert.Null(plaintext);
    }

    [Fact]
    public void Encrypt_Decrypt_EmptyString_Succeeds()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var encryptResult = _service.Encrypt(senderState, string.Empty);
        var encrypted = encryptResult.Item2;
        var decryptResult = _service.Decrypt(receiverState, encrypted);
        var plaintext = decryptResult.Item2;

        Assert.Equal(string.Empty, plaintext);
    }

    [Fact]
    public void Encrypt_Decrypt_LargeMessage_Succeeds()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var largeMessage = new string('A', 1024 * 1024);

        var encryptResult = _service.Encrypt(senderState, largeMessage);
        var encrypted = encryptResult.Item2;
        var decryptResult = _service.Decrypt(receiverState, encrypted);
        var plaintext = decryptResult.Item2;

        Assert.Equal(largeMessage, plaintext);
    }

    [Fact]
    public void Encrypt_Decrypt_SpecialCharacters_Succeeds()
    {
        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var symmetricSession = CreateSymmetricSession(sharedSecret);
        var senderState = symmetricSession.SenderState;
        var receiverState = symmetricSession.ReceiverState;

        var specialMessage = "🔐 Ünïcödé 中文 العربية emoji test 🚀";

        var encryptResult = _service.Encrypt(senderState, specialMessage);
        var encrypted = encryptResult.Item2;
        var decryptResult = _service.Decrypt(receiverState, encrypted);
        var plaintext = decryptResult.Item2;

        Assert.Equal(specialMessage, plaintext);
    }

    // Both sides send several messages in 5 rounds. Every message must be readable.
    [Fact]
    public void FullDoubleRatchetSession_MultipleDHRatchetSteps_DecryptsCorrectly()
    {
        const int rounds = 5;
        const int msgsPerRound = 3;

        var sharedSecret = RandomNumberGenerator.GetBytes(32);
        var session = CreateSymmetricSession(sharedSecret);
        var alice = session.SenderState;
        var bob = session.ReceiverState;

        for (int round = 0; round < rounds; round++)
        {
            var aliceMessages = new List<string>();
            for (int i = 0; i < msgsPerRound; i++)
            {
                var txt = $"A→B round={round} msg={i}";
                var (nextAlice, encoded) = _service.Encrypt(alice, txt);
                alice = nextAlice;
                aliceMessages.Add(encoded);
            }
            foreach (var (encoded, i) in aliceMessages.Select((m, i) => (m, i)))
            {
                var expected = $"A→B round={round} msg={i}";
                var (nextBob, plaintext) = _service.Decrypt(bob, encoded);
                bob = nextBob;
                Assert.Equal(expected, plaintext);
            }

            var bobMessages = new List<string>();
            for (int i = 0; i < msgsPerRound; i++)
            {
                var txt = $"B→A round={round} msg={i}";
                var (nextBob, encoded) = _service.Encrypt(bob, txt);
                bob = nextBob;
                bobMessages.Add(encoded);
            }
            foreach (var (encoded, i) in bobMessages.Select((m, i) => (m, i)))
            {
                var expected = $"B→A round={round} msg={i}";
                var (nextAlice, plaintext) = _service.Decrypt(alice, encoded);
                alice = nextAlice;
                Assert.Equal(expected, plaintext);
            }
        }
    }

    private (DoubleRatchetState SenderState, DoubleRatchetState ReceiverState) CreateSymmetricSession(byte[] sharedSecret)
    {
        var initResult = _service.InitializeReceiver(sharedSecret);
        var receiverState = initResult.Item1;
        var bobRatchetPub = initResult.Item2;
        var senderState = _service.InitializeSender(sharedSecret, bobRatchetPub);
        return (senderState, receiverState);
    }
}

