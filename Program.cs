
// setup app
using System.Collections.Concurrent;

var Builder = WebApplication.CreateBuilder(args);
Builder.Services.ConfigureHttpJsonOptions(Options =>
{
    Options.SerializerOptions.IncludeFields = true;
});
var App = Builder.Build();

// password to manage core operation
string Current_master_password = Environment.GetEnvironmentVariable("MASTER_PASSWORD") ?? "ChangeMe123";
bool Is_active = true; // master switch whether to keep runing service or not
const int Max_User_Count = 1000;

// data handler
Lock Sync_lock = new(); // for list
ConcurrentDictionary<int, User_Slot> Data_store = new();
List<int> Id_order = new(Max_User_Count / 4);  // to remove old ones

int Next_index = 0; // tracks circular overwrite index in Id_order (0 .. Max_User_Count - 1)

// 1. Create user: appends while space exists, otherwise overwrites Next_index only after Live_till expires
App.MapPost(End_Point.Create_User, (Create_Room_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (string.IsNullOrWhiteSpace(Req.Password))
        return Results.BadRequest("Password is required.");

    int New_id;
    lock (Sync_lock)
    {
        if (Id_order.Count < Max_User_Count)
        {
            // make new id
            New_id = App_Func.Generate_Unique_Id(Data_store);
            
            // store new user slot
            Data_store[New_id] = new User_Slot(Req.Password);
            Id_order.Add(New_id);
        }
        else
        {
            // if no slot left 
            int Old_id = Id_order[Next_index];
            if (Data_store.TryGetValue(Old_id, out User_Slot? Old_slot) && DateTime.UtcNow < Old_slot.Live_till)
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            // remove early ones if  thier time's up
            Data_store.Remove(Old_id, out var Old_val);
            New_id = App_Func.Generate_Unique_Id(Data_store);

            // store new user slot
            Data_store[New_id] = new User_Slot(Req.Password);
            Id_order[Next_index] = New_id;
        }

        // to next slot
        Next_index = (Next_index + 1) % Max_User_Count;
    }

    return Results.Ok(New_id);
});

// 2. Force create user: uses master password, ignores Live_till when full, obeys Is_active
App.MapPost(End_Point.Force_Create_User, (Force_Create_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active)) // not active means i closed it for some reason
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (string.IsNullOrWhiteSpace(Req.Password))
        return Results.BadRequest("Password is required.");

    if (!App_Func.Check_Password(Req.Master_password, Volatile.Read(ref Current_master_password)))
        return Results.Unauthorized(); // Force power is for Admin only via master password

    int New_id;
    lock (Sync_lock)
    {
        if (Id_order.Count < Max_User_Count)
        {
            // make new id
            New_id = App_Func.Generate_Unique_Id(Data_store);
            
            // store new user slot
            Data_store[New_id] = new User_Slot(Req.Password);
            Id_order.Add(New_id);
        }
        else
        {
            // if no slot left 
            int Old_id = Id_order[Next_index];

            // remove early ones if  thier time's up
            Data_store.Remove(Old_id, out var Old_val);
            New_id = App_Func.Generate_Unique_Id(Data_store);

            // store new user slot
            Data_store[New_id] = new User_Slot(Req.Password);
            Id_order[Next_index] = New_id;
        }

        // to next slot
        Next_index = (Next_index + 1) % Max_User_Count;
    }

    return Results.Ok(New_id);
});

// 3. Write bytes into pre-allocated Slot.Data using Data_Dto
App.MapPost(End_Point.Write_Data, (Data_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active)) 
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (Req.Data is null || Req.Data.Length > User_Slot.Max_Data_Bytes)
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    
    if (Req.Data.Length < 1)
        return Results.StatusCode(StatusCodes.Status400BadRequest);
    
    lock (Sync_lock)
    {
        // must be after lock for safety
        if (!Data_store.TryGetValue(Req.Id, out User_Slot? Slot))
            return Results.NotFound();

        if (!App_Func.Check_Password(Req.Password, Slot.Password))
            return Results.Unauthorized();

        // all good so cpy data and set len to read later
        Req.Data.CopyTo(Slot.Data, 0); // will try to copy as much data Req.Data has
        Slot.Data_to_read = Req.Data.Length;
    }

    // ret how much data stored
    return Results.Ok(Req.Data.Length);
});

// 4. Read bytes from Slot.Data using Data_Dto (POST required for body DTO)
App.MapPost(End_Point.Read_Data, (Data_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    // empty buffer initially
    byte[] Payload = [];

    lock (Sync_lock)
    {
        if (!Data_store.TryGetValue(Req.Id, out User_Slot? Slot))
            return Results.NotFound();

        if (!App_Func.Check_Password(Req.Password, Slot.Password))
            return Results.Unauthorized();

        // Copy inside lock so a concurrent Write_Data cannot cause a torn read
        Payload = new byte[Slot.Data_to_read];
        Slot.Data.AsSpan(0, Payload.Length).CopyTo(Payload); // aAsSpan so it writes as much needed not full buffer
    }

    // send bytes directly
    return Results.Bytes(Payload, "application/octet-stream");
});

// 5. Change master password (obeys Is_active)
App.MapPost(End_Point.Change_Password, (Change_Password_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (string.IsNullOrWhiteSpace(Req.New_password))
        return Results.BadRequest("New password is required.");

    lock (Sync_lock)
    {
        if (!App_Func.Check_Password(Req.Master_password, Current_master_password))
            return Results.Unauthorized();

        Current_master_password = Req.New_password;
    }

    return Results.Ok();
});

// 6. Master switch (always active regardless of Is_active)
App.MapPost(End_Point.Master_Switch, (Master_Switch_Dto Req) =>
{
    if (!App_Func.Check_Password(Req.Master_password, Volatile.Read(ref Current_master_password)))
        return Results.Unauthorized();

    Volatile.Write(ref Is_active, Req.Is_on);
    return Results.Ok(Req.Is_on);
});

// all done let see
App.Run();
