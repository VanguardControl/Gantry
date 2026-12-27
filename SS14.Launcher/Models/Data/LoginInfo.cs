using System;
using Microsoft.Toolkit.Mvvm.ComponentModel;

namespace SS14.Launcher.Models.Data;

public partial class LoginInfo : ObservableObject
{
    public Guid UserId;
    public string? Username;
    [ObservableProperty] private LoginToken _token;

    public override string ToString()
    {
        // This ends up in the log, and players give their logs to others.
        return "an account";
    }
}
