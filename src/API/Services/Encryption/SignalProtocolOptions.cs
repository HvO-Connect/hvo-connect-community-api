﻿namespace API.Services.Encryption;

public sealed class SignalProtocolOptions
{
    // Checks format and length of all keys. Only turn it on when all apps send correct keys.
    public bool StrictKeyValidation { get; set; }

    // One-time keys that a device must send when it registers
    public int MinimumPreKeysOnRegister { get; set; }
}