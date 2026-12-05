// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
namespace AzureTableArchiver

open System
open Azure.Data.Tables

module EntitySerialization =

    /// Stable numeric archive identifiers, independent of the table SDK.
    type EdmType =
        | String = 0
        | Binary = 1
        | Boolean = 2
        | DateTime = 3
        | Double = 4
        | Guid = 5
        | Int32 = 6
        | Int64 = 7

    /// JSON serializable view of a table property, compatible with legacy archives.
    type PropertyValue =
        { EdmType : EdmType
          StringValue : string
          BinaryValue : byte array
          BooleanValue : Nullable<bool>
          DateTimeValue : Nullable<DateTime>
          DoubleValue : Nullable<Double>
          GuidValue : Nullable<Guid>
          Int32Value : Nullable<Int32>
          Int64Value : Nullable<Int64> }
    with
        /// Default record with every field set to default values - null / Nullable()
        static member Default =
            {
                EdmType = EdmType.String
                StringValue = null
                BinaryValue = null
                BooleanValue = Nullable ()
                DateTimeValue = Nullable ()
                DoubleValue = Nullable ()
                GuidValue = Nullable ()
                Int32Value = Nullable ()
                Int64Value = Nullable ()
            }
        /// Decode an archive property to the CLR types used by Azure.Data.Tables.
        static member AsObject (propertyValue:PropertyValue) : obj =
            match propertyValue.EdmType with
            | EdmType.String -> box propertyValue.StringValue
            | EdmType.Binary -> box propertyValue.BinaryValue
            | EdmType.Boolean -> box propertyValue.BooleanValue
            | EdmType.DateTime -> box propertyValue.DateTimeValue
            | EdmType.Double -> box propertyValue.DoubleValue
            | EdmType.Guid -> box propertyValue.GuidValue
            | EdmType.Int32 -> box propertyValue.Int32Value
            | EdmType.Int64 -> box propertyValue.Int64Value
            | _ -> invalidArg "propertyValue" "Unknown archive EDM type"
        /// Encode supported CLR types without changing the archive schema.
        static member OfObject (value:obj) : PropertyValue =
            match value with
            | null -> PropertyValue.Default
            | :? string as v -> { PropertyValue.Default with StringValue = v }
            | :? (byte array) as v -> { PropertyValue.Default with EdmType = EdmType.Binary; BinaryValue = v }
            | :? BinaryData as v -> { PropertyValue.Default with EdmType = EdmType.Binary; BinaryValue = v.ToArray() }
            | :? bool as v -> { PropertyValue.Default with EdmType = EdmType.Boolean; BooleanValue = Nullable v }
            | :? DateTime as v -> { PropertyValue.Default with EdmType = EdmType.DateTime; DateTimeValue = Nullable v }
            | :? DateTimeOffset as v -> { PropertyValue.Default with EdmType = EdmType.DateTime; DateTimeValue = Nullable v.UtcDateTime }
            | :? double as v -> { PropertyValue.Default with EdmType = EdmType.Double; DoubleValue = Nullable v }
            | :? Guid as v -> { PropertyValue.Default with EdmType = EdmType.Guid; GuidValue = Nullable v }
            | :? int as v -> { PropertyValue.Default with EdmType = EdmType.Int32; Int32Value = Nullable v }
            | :? int64 as v -> { PropertyValue.Default with EdmType = EdmType.Int64; Int64Value = Nullable v }
            | _ -> invalidArg "value" $"Unsupported table property type: {value.GetType().FullName}"

    /// Extension methods on TableEntity for converting to and from legacy JSON.
    type TableEntity with
        /// Converts this to a dictionary of PropertyValue records and serializes it to JSON.
        member this.ToJson () =
            let props =
                this
                |> Seq.filter (fun kvp ->
                    kvp.Key <> "PartitionKey" && kvp.Key <> "RowKey"
                    && kvp.Key <> "Timestamp" && kvp.Key <> "odata.etag")
                |> Seq.map (fun kvp -> kvp.Key, (PropertyValue.OfObject kvp.Value))
                |> dict
            System.Text.Json.JsonSerializer.Serialize (props, System.Text.Json.JsonSerializerOptions (DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull))
        /// Load custom properties; keys come from the archive directory structure.
        member this.LoadJson (json:string) =
            let (dictionary:System.Collections.Generic.Dictionary<string, PropertyValue>) = System.Text.Json.JsonSerializer.Deserialize json
            for kvp in dictionary do
                this.[kvp.Key] <- kvp.Value |> PropertyValue.AsObject
            this
