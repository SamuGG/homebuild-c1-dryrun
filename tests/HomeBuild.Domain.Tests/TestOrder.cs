using HomeBuild.Testing;

// C6 Lab 3 (moved to HomeBuild.Testing in Lab 5): a seeded random order at every level.
[assembly: TestCollectionOrderer(typeof(SeededOrderer))]
[assembly: TestClassOrderer(typeof(SeededOrderer))]
[assembly: TestMethodOrderer(typeof(SeededOrderer))]
[assembly: TestCaseOrderer(typeof(SeededOrderer))]
