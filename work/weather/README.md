# 附近城市名

`cities.gz` 根据 [GeoNames](https://www.geonames.org/) 的公开城市中心和别名生成，原始数据 © GeoNames，按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 提供。此处做了地名筛选、简体转换、去重、坐标取整和压缩。字段和许可详见 [GeoNames 数据说明](https://download.geonames.org/export/dump/readme.txt)。

该表包含 1,851 个地点，优先收录中国城市，其他地区选取有可识别中文别名的主要城市。城市中心不能精确表示行政区边界，地名也可能因行政区划变更而过时。应用在本机查找距离输入坐标 30 公里以内最近的中心点，并标为“附近”。没有合适结果时显示“我的位置”。此名称仅用于展示，天气查询始终使用定位模块提供的概略坐标。

## 更新数据

编译和运行应用都不需要下载原始数据。需要更新索引时，将以下两个原始 ZIP 放在此目录，在 Windows 上用 Python 3.9 或更高版本运行 `python build-cities.py`。脚本使用 Windows 自带的简体中文转换功能，不访问网络。只需分发脚本、本说明及生成的 `cities.gz`。

* [cities15000.zip](https://download.geonames.org/export/dump/cities15000.zip) 提供 WGS84 城市中心及别名。本次使用的 SHA-256 为 `bbd1ce7d95df61a4e08dfeb1c17c5f52801639831f2e3f62e0c5885f565782a3`。
* [alternatenames/CN.zip](https://download.geonames.org/export/dump/alternatenames/CN.zip) 提供带语言标记的中国地名。本次使用的 SHA-256 为 `d44a64d54fad4a613033f35698822aa0350b0747c772ebef52920fdea26b2f15`。

GeoNames 会更新源数据，新版的文件校验值和地点数量可能不同。解压索引后每行依次为纬度乘以 100、经度乘以 100 和地名，使用 UTF-8 编码，字段用制表符分隔。
