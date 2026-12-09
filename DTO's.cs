// 1. Master switch DTO
sealed record Master_Switch_Dto
{
    public string Master_password = "";
    public bool Is_on;
}

// 2. Data read/write DTO (Data is ignored when calling Read_Data)
sealed record Data_Dto
{
    public int Id;
    public string Password = "";
    public byte[] Data = [];
}

// 3. Create room/user DTO
sealed record Create_Room_Dto
{
    public string Password = "";
}

// 4. Force create DTO
sealed record Force_Create_Dto
{
    public string Master_password = "";
    public string Password = "";
}

// 5. Change master password DTO
sealed record Change_Password_Dto
{
    public string Master_password = "";
    public string New_password = "";
}