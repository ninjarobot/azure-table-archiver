// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
module IntegrationTests

open System
open System.IO
open Expecto
open Azure.Data.Tables
open Microsoft.Azure.Storage.Blob
open AzureTableArchiver
open AzureTableArchiver.EntitySerialization

[<Tests>]
let tests =
    testSequenced <| testList "Azure integration" [
        testAsync "Legacy archive restores into a new Azure table" {
            let connection = Environment.GetEnvironmentVariable("ARCHIVER_STORAGE_CONNECTION_STRING")
            if String.IsNullOrWhiteSpace connection then
                skiptest "Set ARCHIVER_STORAGE_CONNECTION_STRING to run against Azure"
            let service = TableServiceClient(connection)
            let tableName = "legacy" + Guid.NewGuid().ToString("N")
            let path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
            let partitionPath = Path.Combine(path, tableName, "partition")
            Directory.CreateDirectory(partitionPath) |> ignore
            let json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-entity.json")).Trim()
            File.WriteAllText(Path.Combine(partitionPath, "row.json"), json)
            try
                do! Restore.restoreTables service path
                let! restored = service.GetTableClient(tableName).GetEntityAsync<TableEntity>("partition", "row") |> Async.AwaitTask
                Expect.isTrue
                    (Newtonsoft.Json.Linq.JToken.DeepEquals(
                        Newtonsoft.Json.Linq.JToken.Parse(restored.Value.ToJson()),
                        Newtonsoft.Json.Linq.JToken.Parse(json)))
                    "Legacy archive must restore all types into a newly created table"
                printfn "Legacy Cosmos archive restored and verified in Azure with Azure.Data.Tables"
            finally
                try
                    service.DeleteTableAsync(tableName).GetAwaiter().GetResult() |> ignore
                with :? Azure.RequestFailedException as error when error.Status = 404 -> ()
                Directory.Delete(path, true)
        }
        testAsync "Paged backup, blob archive and replace restore round trip" {
            let connection = Environment.GetEnvironmentVariable("ARCHIVER_STORAGE_CONNECTION_STRING")
            if String.IsNullOrWhiteSpace connection then
                skiptest "Set ARCHIVER_STORAGE_CONNECTION_STRING to run against a dedicated Azure storage account"
            let service = TableServiceClient(connection)
            let blobs = Microsoft.Azure.Storage.CloudStorageAccount.Parse(connection).CreateCloudBlobClient()
            let suffix = Guid.NewGuid().ToString("N")
            let tableName = "archiver" + suffix
            let container = blobs.GetContainerReference("archiver" + suffix)
            let table = service.GetTableClient(tableName)
            let path = Path.Combine(Path.GetTempPath(), suffix)
            let download = Path.Combine(Path.GetTempPath(), suffix + "download")
            let timestamp = DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)
            let guid = Guid("93a7a7e7-9fef-4ad0-a4e4-b77889738d29")
            try
                do! table.CreateIfNotExistsAsync() |> Async.AwaitTask |> Async.Ignore
                // More than the service's default 1,000-row page, across partitions.
                for first in 0 .. 100 .. 1100 do
                    let batch = ResizeArray<TableTransactionAction>()
                    for index in first .. min (first + 99) 1104 do
                        let entity = TableEntity($"p{first / 100:D2}", $"{index:D4}")
                        entity.["text"] <- box ($"row-{index}")
                        entity.["binary"] <- box [| 0uy; 1uy; 255uy |]
                        entity.["boolean"] <- box true
                        entity.["datetime"] <- box timestamp
                        entity.["double"] <- box 1.25
                        entity.["guid"] <- box guid
                        entity.["int32"] <- box index
                        entity.["int64"] <- box Int64.MaxValue
                        batch.Add(TableTransactionAction(TableTransactionActionType.Add, entity))
                    do! table.SubmitTransactionAsync(batch) |> Async.AwaitTask |> Async.Ignore
                let! tables = Backup.listStorageTables service
                Expect.contains tables tableName "Created table must be listed"
                do! Backup.dumpTableToJsonFiles service (tableName, path)
                Expect.equal (Directory.GetFiles(path, "*.json", SearchOption.AllDirectories).Length) 1105 "Every service page must be backed up"
                let location = { BackupPath = path; BackupContainer = container.Name; ArchiveName = "roundtrip" }
                let! uploaded = ContainerSync.syncToContainer blobs None location
                Expect.equal uploaded (Ok ()) "Blob upload must succeed"
                let restoreLocation = { RestorePath = download; BackupContainer = container.Name; ArchiveName = "roundtrip" }
                let! downloaded = ContainerSync.syncFromContainer blobs None restoreLocation
                Expect.equal downloaded (Ok ()) "Blob download must succeed"
                Expect.equal (Directory.GetFiles(download, "*.json", SearchOption.AllDirectories).Length) 1105 "Every archived file must download"
                let changed = TableEntity("p00", "0000")
                changed.["obsolete"] <- box "must be removed by replace"
                do! table.UpsertEntityAsync(changed, TableUpdateMode.Replace) |> Async.AwaitTask |> Async.Ignore
                let leftover = TableEntity("extra", "untouched")
                leftover.["text"] <- box "keep"
                do! table.AddEntityAsync(leftover) |> Async.AwaitTask |> Async.Ignore
                // Delete a row too, proving restore inserts missing entities.
                do! table.DeleteEntityAsync("p11", "1104") |> Async.AwaitTask |> Async.Ignore
                do! Restore.restoreTables service download
                for index in 0 .. 1104 do
                    let! result = table.GetEntityAsync<TableEntity>($"p{index / 100:D2}", $"{index:D4}") |> Async.AwaitTask
                    let actual = result.Value
                    Expect.equal (actual.GetString("text")) ($"row-{index}") "String must round trip"
                    Expect.sequenceEqual (actual.GetBinary("binary")) [| 0uy; 1uy; 255uy |] "Binary must round trip"
                    Expect.equal (actual.GetBoolean("boolean").Value) true "Boolean must round trip"
                    Expect.equal (actual.GetDateTime("datetime").Value) timestamp "UTC timestamp must round trip"
                    Expect.equal (actual.GetDouble("double").Value) 1.25 "Double must round trip"
                    Expect.equal (actual.GetGuid("guid").Value) guid "Guid must round trip"
                    Expect.equal (actual.GetInt32("int32").Value) index "Int32 must round trip"
                    Expect.equal (actual.GetInt64("int64").Value) Int64.MaxValue "Int64 must round trip"
                    Expect.isFalse (actual.ContainsKey("obsolete")) "Restore must replace rather than merge"
                let! kept = table.GetEntityAsync<TableEntity>("extra", "untouched") |> Async.AwaitTask
                Expect.equal (kept.Value.GetString("text")) "keep" "Rows outside the archive must remain"
                printfn "Azure round trip verified: 1105 rows, all eight EDM types, blob upload/download, insert/replace, untouched extra row"
            finally
                // Delete only resources uniquely created by this test, not the account.
                service.DeleteTableAsync(tableName).GetAwaiter().GetResult() |> ignore
                container.DeleteIfExistsAsync().GetAwaiter().GetResult() |> ignore
                if Directory.Exists path then Directory.Delete(path, true)
                if Directory.Exists download then Directory.Delete(download, true)
        }
    ]
