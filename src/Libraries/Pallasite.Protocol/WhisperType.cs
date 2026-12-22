namespace Pallasite.API;

public enum WhisperType : byte
{
    CHAT = 0,
    UNKNOWN_RECIPIENT = 1,
    ERROR = 4 // the message is shown as an error from the target
}