namespace Pallasite.API;

public enum WhisperType : byte
{
    CHAT = 0,
    UNKNOWN_RECIPIENT = 1,
    ERROR = 4, // the message is shown as an error from the target
    STAFF = 5 // a line of a staff member, which the client shows in another colour
}