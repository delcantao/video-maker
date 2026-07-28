using System.Runtime.InteropServices;
using VideoMaker.Web.Security;

Console.Write("Nova senha administrativa: ");
var securePassword = ReadPassword();
Console.WriteLine();
Console.Write("Confirme a senha: ");
var secureConfirmation = ReadPassword();
Console.WriteLine();

var passwordPointer = IntPtr.Zero;
var confirmationPointer = IntPtr.Zero;
try
{
    passwordPointer = Marshal.SecureStringToBSTR(securePassword);
    confirmationPointer = Marshal.SecureStringToBSTR(secureConfirmation);
    var password = Marshal.PtrToStringBSTR(passwordPointer);
    var confirmation = Marshal.PtrToStringBSTR(confirmationPointer);
    if (password.Length < 12)
    {
        Console.Error.WriteLine("Use uma senha com pelo menos 12 caracteres.");
        return 1;
    }

    if (!string.Equals(password, confirmation, StringComparison.Ordinal))
    {
        Console.Error.WriteLine("As senhas não coincidem.");
        return 1;
    }

    Console.WriteLine();
    Console.WriteLine("Copie o valor abaixo para AdminAuth__PasswordHash:");
    Console.WriteLine(AdminPasswordHasher.Hash(password));
    return 0;
}
finally
{
    if (passwordPointer != IntPtr.Zero)
    {
        Marshal.ZeroFreeBSTR(passwordPointer);
    }

    if (confirmationPointer != IntPtr.Zero)
    {
        Marshal.ZeroFreeBSTR(confirmationPointer);
    }

    securePassword.Dispose();
    secureConfirmation.Dispose();
}

static System.Security.SecureString ReadPassword()
{
    var value = new System.Security.SecureString();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
        {
            value.MakeReadOnly();
            return value;
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (value.Length > 0)
            {
                value.RemoveAt(value.Length - 1);
                Console.Write("\b \b");
            }

            continue;
        }

        if (!char.IsControl(key.KeyChar))
        {
            value.AppendChar(key.KeyChar);
            Console.Write('*');
        }
    }
}
