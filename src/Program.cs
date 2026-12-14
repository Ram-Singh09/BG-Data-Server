using System.Collections.Concurrent;

var Builder = WebApplication.CreateBuilder(args);
Builder.Services.ConfigureHttpJsonOptions(Options =>
{
    Options.SerializerOptions.IncludeFields = true;
});
var App = Builder.Build();

// password to manage core operation
string Current_master_password = Environment.GetEnvironmentVariable("MASTER_PASSWORD") ?? "ChangeMe123";
bool Is_active = true; // master switch whether to keep running service or not
const int Max_Mem_Alloc = 1024 * 1024 * 128; // 128 MB global ceiling

// data handler
Lock Sync_lock = new();
ConcurrentDictionary<int, User_Slot> Data_store = new();
int Mem_allocated = 0;
DateTime Last_cleanup = DateTime.UtcNow;

static void Cleanup_Expired_Slots(ConcurrentDictionary<int, User_Slot> Data_store, ref int Mem_allocated)
{
    DateTime Now = DateTime.UtcNow;

    foreach (var Entry in Data_store)
    {
        if ((Now - Entry.Value.Created_at).TotalMinutes > User_Slot.Slot_Timeout_Mins)
        {
            if (Data_store.Remove(Entry.Key, out User_Slot? Removed_slot) && Removed_slot is not null)
                Mem_allocated -= Removed_slot.Data.Length;
        }
    }

    if (Data_store.IsEmpty)
        Mem_allocated = 0;
}

// 1. Create user: allocates exact requested bytes if total stays within Max_Mem_Alloc
App.MapPost(End_Point.Create_User, (Create_Room_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (string.IsNullOrWhiteSpace(Req.Password))
        return Results.BadRequest("Password is required.");

    if (Req.Byte_count < 1)
        return Results.BadRequest("Byte count must be at least 1.");

    if (Req.Byte_count > User_Slot.Max_Data_Bytes)
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

    int New_id;
    lock (Sync_lock)
    {
        DateTime Now = DateTime.UtcNow;
        if ((Now - Last_cleanup).TotalMinutes > User_Slot.Slot_Timeout_Mins)
        {
            Cleanup_Expired_Slots(Data_store, ref Mem_allocated);
            Last_cleanup = Now;
        }

        if (Mem_allocated + Req.Byte_count > Max_Mem_Alloc)
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        New_id = App_Func.Generate_Unique_Id(Data_store);
        Data_store[New_id] = new User_Slot(Req.Password, Req.Byte_count);
        Mem_allocated += Req.Byte_count;
    }

    return Results.Ok(New_id);
});

// 2. Force create user: cleans expired slots, then evicts remaining slots until requested bytes fit
App.MapPost(End_Point.Force_Create_User, (Force_Create_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    if (string.IsNullOrWhiteSpace(Req.Password))
        return Results.BadRequest("Password is required.");

    if (Req.Byte_count < 1)
        return Results.BadRequest("Byte count must be at least 1.");

    if (Req.Byte_count > User_Slot.Max_Data_Bytes)
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

    if (!App_Func.Check_Password(Req.Master_password, Volatile.Read(ref Current_master_password)))
        return Results.Unauthorized();

    int New_id;
    lock (Sync_lock)
    {
        DateTime Now = DateTime.UtcNow;
        if ((Now - Last_cleanup).TotalMinutes > User_Slot.Slot_Timeout_Mins)
        {
            Cleanup_Expired_Slots(Data_store, ref Mem_allocated);
            Last_cleanup = Now;
        }

        while (Mem_allocated + Req.Byte_count > Max_Mem_Alloc && Data_store.Count > 0)
        {
            int Old_id = Data_store.Keys.First();
            if (Data_store.Remove(Old_id, out User_Slot? Removed_slot) && Removed_slot is not null)
                Mem_allocated -= Removed_slot.Data.Length;
        }

        if (Data_store.Count == 0)
            Mem_allocated = 0;

        New_id = App_Func.Generate_Unique_Id(Data_store);
        Data_store[New_id] = new User_Slot(Req.Password, Req.Byte_count);
        Mem_allocated += Req.Byte_count;
    }

    return Results.Ok(New_id);
});

// 3. Free user slot: releases slot and reclaims allocated bytes
App.MapPost(End_Point.Free_User, (Free_User_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    lock (Sync_lock)
    {
        if (!Data_store.TryGetValue(Req.Id, out User_Slot? Slot))
            return Results.NotFound();

        if (!App_Func.Check_Password(Req.Password, Slot.Password))
            return Results.Unauthorized();

        if (Data_store.Remove(Req.Id, out User_Slot? Removed_slot) && Removed_slot is not null)
            Mem_allocated -= Removed_slot.Data.Length;
    }

    return Results.Ok();
});

// 4. Write bytes into Slot.Data using Data_Dto (must fit within slot's allocated Byte_count)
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
        if (!Data_store.TryGetValue(Req.Id, out User_Slot? Slot))
            return Results.NotFound();

        if (!App_Func.Check_Password(Req.Password, Slot.Password))
            return Results.Unauthorized();

        if (Req.Data.Length > Slot.Data.Length)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        Req.Data.CopyTo(Slot.Data, 0);
        Slot.Data_to_read = Req.Data.Length;
    }

    return Results.Ok(Req.Data.Length);
});

// 5. Read bytes from Slot.Data using Data_Dto
App.MapPost(End_Point.Read_Data, (Data_Dto Req) =>
{
    if (!Volatile.Read(ref Is_active))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    byte[] Payload = [];

    lock (Sync_lock)
    {
        if (!Data_store.TryGetValue(Req.Id, out User_Slot? Slot))
            return Results.NotFound();

        if (!App_Func.Check_Password(Req.Password, Slot.Password))
            return Results.Unauthorized();

        Payload = new byte[Slot.Data_to_read];
        Slot.Data.AsSpan(0, Payload.Length).CopyTo(Payload);
    }

    return Results.Bytes(Payload, "application/octet-stream");
});

// 6. Change master password (obeys Is_active)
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

// 7. Master switch (always active regardless of Is_active)
App.MapPost(End_Point.Master_Switch, (Master_Switch_Dto Req) =>
{
    if (!App_Func.Check_Password(Req.Master_password, Volatile.Read(ref Current_master_password)))
        return Results.Unauthorized();

    Volatile.Write(ref Is_active, Req.Is_on);
    return Results.Ok(Req.Is_on);
});

App.Run();
