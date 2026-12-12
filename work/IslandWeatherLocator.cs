using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;
using Windows.Foundation;
using Windows.Security.Authorization.AppCapabilityAccess;

internal static class IslandWeatherLocator {
    // Keep the consent prompt on the foreground UI thread. A periodic refresh
    // must fail closed when Windows cannot confirm an existing grant.
    static bool AlreadyAllowed(){
        return AppCapability.Create("location").CheckAccess()==AppCapabilityAccessStatus.Allowed;
    }

    // The split system winmd references do not support AsTask in this build.
    static async Task<T> Read<T>(IAsyncOperation<T> operation,CancellationToken token){
        try{
            while(operation.Status==AsyncStatus.Started)await Task.Delay(50,token);
            token.ThrowIfCancellationRequested();
            return operation.GetResults();
        }finally{
            if(operation.Status==AsyncStatus.Started)operation.Cancel();
            else operation.Close();
        }
    }

    internal static double[] Approximate(double latitude,double longitude){
        if(!(latitude>=-90 && latitude<=90 && longitude>=-180 && longitude<=180))
            throw new InvalidOperationException("定位结果无效，请手动选择城市");
        return new[]{
            Math.Round(latitude,1,MidpointRounding.AwayFromZero),
            Math.Round(longitude,1,MidpointRounding.AwayFromZero)
        };
    }

    internal static async Task<double[]> Locate(bool interactive,CancellationToken token,Action<bool> prompt=null){
        token.ThrowIfCancellationRequested();
        Geoposition position;
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
            try{
                if(interactive){
                    timeout.CancelAfter(TimeSpan.FromSeconds(45));
                    if(prompt!=null)prompt(true);
                    try{
                        var access=await Read(Geolocator.RequestAccessAsync(),timeout.Token);
                        if(access!=GeolocationAccessStatus.Allowed)throw new UnauthorizedAccessException();
                    }finally{if(prompt!=null)prompt(false);}
                }else if(!AlreadyAllowed())throw new UnauthorizedAccessException();
                timeout.Token.ThrowIfCancellationRequested();
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                var locator=new Geolocator{DesiredAccuracyInMeters=10000};
                position=await Read(locator.GetGeopositionAsync(TimeSpan.FromMinutes(5),
                    TimeSpan.FromSeconds(10)),timeout.Token);
            }catch(OperationCanceledException){
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("定位超时，请稍后重试");
            }catch(TimeoutException){
                throw new InvalidOperationException("定位超时，请稍后重试");
            }catch(UnauthorizedAccessException){
                throw new UnauthorizedAccessException("未获定位权限，请检查 Windows 位置设置");
            }catch(Exception){
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("暂时无法定位，请手动选择城市");
            }
        }
        token.ThrowIfCancellationRequested();
        if(position==null || position.Coordinate==null || position.Coordinate.Point==null)
            throw new InvalidOperationException("未获取到位置，请手动选择城市");
        var point=position.Coordinate.Point.Position;
        return Approximate(point.Latitude,point.Longitude);
    }
}
