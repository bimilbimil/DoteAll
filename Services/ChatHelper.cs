using System;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace DoteAll.Services
{
    public static class ChatHelper
    {
        // Runs a text command exactly as if typed into the chat box. Must be called on the framework thread.
        public static unsafe void SendCommand(string command)
        {
            // Never let anything that isn't a slash command reach the chat box — it would be said out loud
            if (string.IsNullOrWhiteSpace(command) || !command.StartsWith('/'))
                throw new ArgumentException("Only slash commands may be sent.", nameof(command));

            var uiModule = UIModule.Instance();
            if (uiModule == null) return;

            var str = Utf8String.FromString(command);
            try
            {
                uiModule->ProcessChatBoxEntry(str, IntPtr.Zero, false);
            }
            finally
            {
                str->Dtor(true);
            }
        }
    }
}
