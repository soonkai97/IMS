namespace Ims.Domain;

/// <summary>What <see cref="User.Authenticate"/> decided about a sign-in attempt, from the facts of the account and whether the password was right.</summary>
public enum LoginDecision
{
    /// <summary>The account is switched off: refused like an unknown one. Nothing changes and nothing is raised.</summary>
    Inactive,

    /// <summary>The account is locked: refused whatever the password was. Nothing changes; <see cref="LoginRefusedWhileLocked"/> is raised.</summary>
    LockedOut,

    /// <summary>The password was wrong and the account carries no lock: the failure is counted; <see cref="LoginFailed"/> is raised.</summary>
    WrongPassword,

    /// <summary>The password was wrong and the account carries a lock afterwards (a new one, or an old one not yet cleared): the failure is counted; <see cref="AccountLockedOut"/> is raised.</summary>
    WrongPasswordAndLockout,

    /// <summary>The password was right and the account may sign in. Nothing has changed yet: the caller reads the rights, then calls <see cref="User.CompleteSignIn"/>.</summary>
    PasswordAccepted
}
