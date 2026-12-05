// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
module MockTables

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open Azure
open Azure.Data.Tables
open Moq

let page token (values:seq<'T>) =
    Page<'T>.FromValues(ResizeArray(values), token, Unchecked.defaultof<Response>)

// Generate pages on demand, including asynchronous completions, without rooting
// prior results in Moq invocation history or a prebuilt list of pages.
let pageable (query:string -> Task<Page<'T>>) onDispose =
    { new AsyncPageable<'T>() with
        override _.AsPages(continuationToken, _) =
            { new IAsyncEnumerable<Page<'T>> with
                member _.GetAsyncEnumerator(cancellationToken) =
                    let mutable current = Unchecked.defaultof<Page<'T>>
                    let mutable token = continuationToken
                    let mutable started = false
                    { new IAsyncEnumerator<Page<'T>> with
                        member _.Current = current
                        member _.MoveNextAsync() =
                            ValueTask<bool>(task {
                                cancellationToken.ThrowIfCancellationRequested()
                                if started && isNull token then
                                    current <- null
                                    return false
                                else
                                    current <- null
                                    let! result = query token
                                    current <- result
                                    token <- result.ContinuationToken
                                    started <- true
                                    return true
                            })
                        member _.DisposeAsync() =
                            current <- null
                            onDispose()
                            ValueTask() } } }

let clientForTable name (rows:AsyncPageable<TableEntity>) =
    let table = Mock<TableClient>(MockBehavior.Strict)
    table.Setup(fun t -> t.QueryAsync<TableEntity>(It.IsAny<string>(), It.IsAny<Nullable<int>>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
        .Returns(rows) |> ignore
    let client = Mock<TableServiceClient>(MockBehavior.Strict)
    client.Setup(fun c -> c.GetTableClient(name)).Returns(table.Object) |> ignore
    client.Object

let entity partition row (properties:(string * obj) list) =
    let result = TableEntity(partition, row)
    for name, value in properties do result.[name] <- value
    result
