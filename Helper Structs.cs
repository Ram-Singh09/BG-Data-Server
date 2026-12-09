sealed record User_Slot
{
    // Vars ---------------------------------

    public readonly DateTime Live_till = DateTime.UtcNow.Add(TimeSpan.FromMinutes(Min_Allowed_Life));
    public string Password = "";
    public readonly byte[] Data = new byte[Max_Data_Bytes];
    public int Data_to_read = 0;

    public const int Max_Data_Bytes = 32 * 1024; // 32 KB ceiling per user slot
    public const byte Min_Allowed_Life = 60; // mins

    // Funcs --------------------------------

    public User_Slot(string Password)
    {
        if (string.IsNullOrEmpty(Password))
        {
            Console.WriteLine("User slot constructor : Password given is empty");
            return;
        }

        this.Password = Password;
    }
    public User_Slot (string Password, byte[] Data)
    {
        if (string.IsNullOrEmpty(Password))
        {
            Console.WriteLine("User slot constructor : Password given is empty");
            return;
        }
        if (Data is null || Data.Length < 1)
        {
            Console.WriteLine("User slot constructor : Data given is empty");
            return;
        }
        if (Data.Length > Max_Data_Bytes)
        {
            Console.WriteLine("User slot constructor : Data given is too big");
            return;
        }

        this.Password = Password;
        Data.CopyTo(this.Data);
        Data_to_read = Data.Length;
    }
};
