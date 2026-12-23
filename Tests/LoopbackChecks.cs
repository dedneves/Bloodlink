using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ULTRAKILL.Bloodlink.Networking;
internal static class LoopbackChecks {
static void Main(){using var host=new LoopbackTransport(true);using var client=new LoopbackTransport(false);int hostPeer=0; bool connected=false;var got=new List<byte[]>();var returned=new List<byte[]>();host.PeerConnected+=id=>hostPeer=id;client.PeerConnected+=id=>connected=true;host.PacketReceived+=(id,data)=>got.Add(data);client.PacketReceived+=(id,data)=>returned.Add(data);
void Pump(Func<bool> done){var timer=Stopwatch.StartNew();while(!done()&&timer.ElapsedMilliseconds<5000){host.Update();client.Update();Thread.Sleep(1);}if(!done())throw new Exception("Loopback timeout");}
Pump(()=>hostPeer!=0&&connected);int checks=2;
for(int i=0;i<100;i++){if(!client.Send(1,BitConverter.GetBytes(i),DeliveryMethod.ReliableOrdered))throw new Exception("Send failed");}
var large=Enumerable.Range(0,900000).Select(i=>(byte)i).ToArray();client.Send(1,large,DeliveryMethod.ReliableOrdered);Pump(()=>got.Count==101);
for(int i=0;i<100;i++){if(BitConverter.ToInt32(got[i])!=i)throw new Exception("Ordering");checks++;}
if(!got[100].SequenceEqual(large))throw new Exception("Fragmented large frame corruption");checks++;
host.SendToAll(large,DeliveryMethod.Unreliable);Pump(()=>returned.Count==1);if(!returned[0].SequenceEqual(large))throw new Exception("Return corruption");checks++;
client.Dispose();Pump(()=>host.PeerCount==0);checks++;
using var replacement=new LoopbackTransport(false);bool joined=false;replacement.PeerConnected+=id=>joined=true;var until=Stopwatch.StartNew();while(!joined&&until.ElapsedMilliseconds<3000){host.Update();replacement.Update();Thread.Sleep(1);}if(!joined||host.PeerCount!=1)throw new Exception("Host did not survive disconnect");checks++;
Console.WriteLine("PASS: "+checks+" actual TCP loopback checks (FIFO, partial frame reads/writes, reconnect). No game or Steam launched.");}}
