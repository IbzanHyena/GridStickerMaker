// Copyright 2025 Ibzan Hyena
// This project (and this file) is licensed under the MIT License.
// See the LICENSE file in the project root, or distributed with this software,
// for more information.

module Program

open System
open System.IO
open Argu
open FSharpPlus
open FSharpPlus.Data
open SixLabors.ImageSharp
open SixLabors.ImageSharp.Processing

[<Literal>]
let StickerSize = 512

type Arguments =
    | [<ExactlyOnce; AltCommandLine("-i")>] Input of string
    | [<Unique; CustomCommandLine("-x")>] X of uint
    | [<Unique; CustomCommandLine("-y")>] Y of uint
    | [<Unique; AltCommandLine("-s")>] Size of uint
    | [<Unique; AltCommandLine("-o")>] Output of string
    | [<Unique>] GridWidth of uint
    | [<Unique>] GridHeight of uint

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Input _ -> "Filepath to the input image"
            | X _ -> "The horizontal position of the square to extract, measured from the left side"
            | Y _ -> "The vertical position of the square to extract, measured from the top"
            | Size _ -> "The short side length of the rectangle to extract"
            | Output _ -> "Output directory"
            | GridWidth _ -> "The width of the grid to create, in number of stickers"
            | GridHeight _ -> "The height of the grid to create, in number of stickers"

let private errorHandler =
    ProcessExiter (function
        | ErrorCode.HelpText -> None
        | _ -> Some ConsoleColor.Red)

type Settings =
    { Input: string
      X: uint
      Y: uint
      S: uint option
      Output: string
      GridWidth: uint
      GridHeight: uint }

module Settings =
    let fromArgv argv =
        let results =
            ArgumentParser.Create<Arguments>(errorHandler = errorHandler).Parse(argv)

        { Input = results.GetResult <@ Input @>
          X = results.TryGetResult <@ X @> |> Option.defaultValue 0u
          Y = results.TryGetResult <@ Y @> |> Option.defaultValue 0u
          S = results.TryGetResult <@ Size @>
          Output = results.TryGetResult <@ Output @> |> Option.defaultValue "."
          GridWidth = results.TryGetResult <@ GridWidth @> |> Option.defaultValue 5u
          GridHeight = results.TryGetResult <@ GridHeight @> |> Option.defaultValue 5u }
    
    let validateDims w h x y =
        Success ()
        <* (if x >= w then Failure [$"x = %i{x} is greater than the image width %i{w}"] else Success ())
        <* (if y >= h then Failure [$"y = %i{y} is greater than the image height %i{h}"] else Success ())
        |> Validation.toResult
    
    let validateSideLength w h x y s =
        Success ()
        <* (if s = 0u then Failure ["s = 0 is invalid"] else Success ())
        <* (if s > w then Failure [$"s = %i{s} is greater than the image width %i{w}"] else Success ())
        <* (if s > h then Failure [$"s = %i{s} is greater than the image height %i{h}"] else Success ())
        <* (if s + x > w then Failure [$"s + x = %i{s} + %i{x} = %i{s + x} is greater than the image width %i{w}"] else Success ())
        <* (if s + y > h then Failure [$"s + y = %i{s} + %i{y} = %i{s + y} is greater than the image height %i{h}"] else Success ())
        |> Validation.toResult
    
    let validateStepSize s gridDimName gridDim stepSize =
        if stepSize = 0u then Failure [$"s / %s{gridDimName} = %i{s} / %i{gridDim} = 0 is invalid"]
        else Success ()
        |> Validation.toResult

    let run
        { Input = input
          X = x
          Y = y
          S = s
          Output = output
          GridWidth = gridWidth
          GridHeight = gridHeight }
        : Result<unit, string list> =
        monad.fx' {
            let image = Image.Load(input)
            let w = uint image.Width
            let h = uint image.Height

            printfn $"Image dimensions: %i{w}x%i{h}"
            printfn $"Offsets: x = %i{x}, y = %i{y}"

            Directory.CreateDirectory(output) |> ignore<DirectoryInfo>

            do! validateDims w h x y

            let s = s |> Option.defaultWith (fun () -> min (w - x) (h - y))
            do! validateSideLength w h x y s

            printfn $"Square side length: %i{s}"
            printfn $"Grid size: %i{gridHeight}x%i{gridWidth}"

            // s is the short side - determine if it's horizontal or vertical
            let shortSideIsWidth = (w - x) <= (h - y)
            let gridDimName = if shortSideIsWidth then "gridWidth" else "gridHeight"
            let gridDim = if shortSideIsWidth then gridWidth else gridHeight
            let stepSize = s / gridDim
            do! validateStepSize s gridDimName gridDim stepSize
            printfn $"Side length of each sticker: %i{stepSize}"

            // Create the sequence of starting points to crop from
            [ for j in 0u .. (gridHeight - 1u) do
                  for i in 0u .. (gridWidth - 1u) -> (x + i * stepSize, y + j * stepSize) ]
            // Crop, resize, and save each sticker
            |> Seq.iteri (fun n (i, j) ->
                printfn $"%i{n + 1} / %i{gridWidth * gridHeight}..."

                use cropped =
                    image.Clone(fun ctx ->
                        ctx
                            .Crop(Rectangle(int i, int j, int stepSize, int stepSize))
                            .Resize(StickerSize, StickerSize, KnownResamplers.Lanczos3)
                        |> ignore<IImageProcessingContext>)

                cropped.Save(Path.Join(output, $"%i{n + 1}.webp")))

            return ()
        }

[<EntryPoint>]
let main argv =
    Settings.fromArgv argv
    |> Settings.run
    |> function
        | Ok() -> 0
        | Error es ->
            let lastColor = Console.ForegroundColor
            Console.ForegroundColor <- ConsoleColor.Red
            Console.Error.WriteLine (sprintf "ERROR: %s" <!> es |> String.concat "\n")
            Console.ForegroundColor <- lastColor
            1
