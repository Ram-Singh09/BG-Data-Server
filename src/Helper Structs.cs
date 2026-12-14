sealed record User_Slot
{
    // Vars ---------------------------------

    public string Password = "";
    public readonly byte[] Data = [];
    public int Data_to_read = 0;
    public readonly DateTime Created_at = DateTime.UtcNow;

    public const int Max_Data_Bytes = 32 * 1024; // 32 KB ceiling per user slot
    public const int Slot_Timeout_Mins = 60;

    // Funcs --------------------------------

    public User_Slot(string Password, int Byte_count)
    {
        if (string.IsNullOrEmpty(Password))
        {
            Console.WriteLine("User slot constructor : Password given is empty");
            return;
        }
        if (Byte_count < 1 || Byte_count > Max_Data_Bytes)
        {
            Console.WriteLine("User slot constructor : Byte count out of range");
            return;
        }

        this.Password = Password;
        Data = new byte[Byte_count];
    }

    public User_Slot(string Password, byte[] Data)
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
        this.Data = new byte[Data.Length];
        Data.CopyTo(this.Data, 0);
        Data_to_read = Data.Length;
    }
}
