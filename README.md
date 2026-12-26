# ScriptableObjectBuilder

ScriptableObjectBuilder는 데이터 목록을 바탕으로 `ScriptableObject` 에셋을 일괄 생성하고 갱신하는 에디터 유틸리티입니다. 원본 데이터와 일치하는 에셋이 있으면 재사용하고, 없으면 새로 생성합니다.


<br>
<br>


## Usage


### TryBuild

원본 데이터와 기존 에셋이 일치하는지를 조건식으로 판단합니다.
```csharp
public class ItemData
{
    public int Id;
    public string Name;
    public int Price;
}
```

```csharp
public class ItemAsset : ScriptableObject
{
    public int Id;
    public int Price;
}
```
```csharp
bool isSuccess = ScriptableObjectBuilder.TryBuild<ItemData, ItemAsset>(
    "Assets/Data",
    "Items",
    items,
    (data, asset) => asset.Id == data.Id,
    data => data.Name,
    (data, asset) =>
    {
        asset.Id = data.Id;
        asset.Price = data.Price;
    });
```

<br>

### TryBuildByKey

원본 데이터와 기존 에셋에서 각각 Key를 추출해 비교합니다. 고유 ID가 있거나 데이터가 많은 경우에 사용합니다.

```csharp
bool isSuccess = ScriptableObjectBuilder.TryBuildByKey<ItemData, ItemAsset, int>(
    "Assets/Data",
    "Items",
    items,
    data => data.Id,
    asset => asset.Id,
    data => data.Name,
    (data, asset) =>
    {
        asset.Id = data.Id;
        asset.Price = data.Price;
    });
```

<br>

### 동작 방식

* 에셋은 `rootPath/folderName/에셋이름.asset` 경로에 생성되며, 폴더가 없으면 자동으로 생성합니다.
* 일치하는 에셋의 이름이나 위치가 다르면 대상 경로로 이동합니다.
* 데이터 값은 자동으로 복사되지 않으므로 `onComplete`에서 할당합니다.
* 원본 데이터에 없는 기존 에셋은 삭제하지 않습니다.


<br>
<br>
