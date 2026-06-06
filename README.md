# DS9490R

A .NET 10 library for working with the Maxim / Analog Devices DS9490R USB 1-Wire adapter through WinUSB on Windows.

The repository currently contains:

- `DS9490R` - the reusable class library
- `Demo` - a small console application that shows how to discover the adapter and talk to 1-Wire temperature sensors

## Features

- Locate a connected DS9490R / DS2490 USB device by interface GUID and VID/PID match
- Open the adapter through WinUSB
- Send low-level DS2490 1-Wire commands
- Reset the 1-Wire bus
- Match or skip ROM
- Read and write bytes and blocks
- Search for connected 1-Wire devices
- Read temperatures from supported DS18x20-family sensors

## Supported sensors

The temperature device helper currently handles these family codes:

- `0x10` - DS18S20 / older DS1820 family
- `0x22` - DS1822
- `0x28` - DS18B20

## Requirements

- Windows
- .NET 10 SDK
- A DS9490R / DS2490 USB adapter
- 1-Wire sensors compatible with the implemented commands
- WinUSB access to the device

## Projects

### `DS9490R`

Main types in the library:

- `WinUsbDs2490Transport` - wraps WinUSB open/read/write/control-transfer operations
- `Ds2490OneWireMaster` - exposes DS2490-based 1-Wire bus operations
- `Ds18x20Device` - reads temperature values from DS18x20 sensors
- `UsbPathFinder` - discovers the device path for a matching USB interface

### `Demo`

The demo application:

1. Finds the DS9490R adapter
2. Opens the USB transport
3. Searches the 1-Wire bus for devices
4. Prints discovered ROM IDs
5. Starts temperature monitoring logic

## Example usage

A minimal library usage flow looks like this:

1. Find the USB device path with `UsbPathFinder`
2. Create `WinUsbDs2490Transport`
3. Call `Open()`
4. Create `Ds2490OneWireMaster`
5. Search ROMs with `SearchRom()`
6. Create `Ds18x20Device` for a discovered 8-byte ROM ID
7. Read temperature with `ReadTemperatureC()`

## Build

From the repository root:

- `dotnet build`
- `dotnet run --project Demo`

## Notes

- The code targets `net10.0`.
- The implementation is focused on Windows and WinUSB.
- Several exception messages and console messages are currently written in Swedish, which matches the current source.

## Status

This project appears to be an early working implementation for DS9490R / DS2490 access from modern .NET. The demo is useful for hardware validation and further development.
