# AutoCalibrator
- AutoCalibrator.CalibrationProvider - отвечает за калибровку (пока не трогаем)
- AutoCalibrator.DataProvider - Отвечает за данные для калибровки (например показания датчиков)
- AutoCalibrator.ModbusMaster - отвечает за соединение с датчиками

## Протоколы связи

Проект `AutoCalibrator.ModbusMaster` содержит три реализации с общим интерфейсом `IMasterProtocol`:

- `ModbusTcpMaster` — стандартный Modbus TCP с MBAP-заголовком;
- `ModbusRtuTcpMaster` — Modbus RTU over TCP, включая CRC16;
- `SiamTcpMaster` — родной Siam-кадр поверх TCP с разделением больших операций на блоки.

Оба Modbus-протокола реализуют `IModbusMaster` и поддерживают:

- `0x03` — `ReadHoldingRegistersAsync`;
- `0x10` — `WriteMultipleRegistersAsync`;
- `0x17` — `ReadWriteMultipleRegistersAsync`.

```csharp
await using var master = new ModbusTcpMaster("192.168.0.10", 502, unitId: 1);
await master.ConnectAsync();

ushort[] values = await master.ReadHoldingRegistersAsync(startAddress: 0, quantity: 4);
await master.WriteMultipleRegistersAsync(startAddress: 10, values: new ushort[] { 100, 200 });
ushort[] actual = await master.ReadWriteMultipleRegistersAsync(
    readAddress: 10,
    readQuantity: 2,
    writeAddress: 10,
    writeValues: new ushort[] { 300, 400 });
```

`SiamTcpMaster` реализует `ISiamMaster` с методами `ReadMemoryAsync` и `WriteMemoryAsync`. Максимальный размер одного запроса задаётся свойством `MaxBlockSize` (по умолчанию 26 байт, как в `SsCore`).

Все обмены одного экземпляра сериализуются. Таймаут задаётся свойством `Timeout`; после сетевой ошибки или таймаута соединение закрывается и требует повторного `ConnectAsync`.

Проверка:

```sh
dotnet test AutoCalibrator.slnx
```
