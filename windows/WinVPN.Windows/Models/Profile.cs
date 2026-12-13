namespace WinVPN.Windows.Models;
public sealed record Profile(string Name, string Raw, string Type)
{
    public override string ToString() => $"{Name}  •  {Type}";
}
